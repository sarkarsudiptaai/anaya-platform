# Inventory integration pass — spec (draft, 2026-12-04)

Status: SPEC ONLY. No code changed. To be built after the services land,
in the same blueprint-v2 pattern as the existing Inventory consumers.
Owner decision needed on §4 only; everything else follows the proven pattern.

## 1. Why this exists

Inventory (5006) was built before POS (5008) and Orders (5009), so it has no
consumers for their events. Until this pass lands, the stock effects below
do NOT happen — a completed POS sale leaves Inventory untouched, and a
confirmed order reserves nothing. Both gaps were recorded at handover in
`POS_EXIT_CHECK.md` §6 and `ORDERS_EXIT_CHECK.md`; this spec consolidates
them and adds the two further legs the event contracts already define
(cancel/release, dispatch/consume), so the pass is five legs, not two.

Queue context: 17 exit checks are queued unrun on Babi's machine (Catalog v2,
Pricing, Procurement, Production, Inventory, Warehouse, POS, Orders, Returns,
Customer, Finance, GST, Planning, Exceptions, Reporting, Integration, Gateway).
This pass does not change that queue and is not a substitute for running it.

## 2. The five missing legs

| # | Event (publisher) | Inventory effect | Payload already carries |
|---|---|---|---|
| L1 | `PosSaleCompleted` (POS 5008) | Consume the POS reservation per line; ledger OUT is written by the consume itself (§3) | TenantId, SaleId, InvoiceNumber, StoreId (non-null), TillId, DaySessionId, GrandTotal, Lines: SkuId, Qty, BatchId? |
| L2 | `PosSaleVoided` (POS 5008) | Stock back: release reservation if still ACTIVE, else post ledger IN | TenantId, SaleId, InvoiceNumber, StoreId (non-null), GrandTotal, Lines: SkuId, Qty, BatchId? |
| L3 | `OrderConfirmed` (Orders 5009) | Create reservation per line, SourceType B2B, SourceId OrderId | TenantId, OrderId, OrderNumber, ChannelId, StoreId (NULLABLE — see §4), B2bCustomerId?, TotalAmount, Lines: SkuId, Qty |
| L4 | `OrderCancelled` (Orders 5009) | Release reservations per line | TenantId, OrderId, OrderNumber, B2bCustomerId?, Lines: SkuId, Qty — NO StoreId (lookup by source finds it, §3) |
| L5 | `OrderFulfilmentDispatched` (Orders 5009) | Consume reservations per line (stock leaves at dispatch, not at delivery) | TenantId, FulfilmentId, OrderId, WarehouseId?, Lines: SkuId, Qty — NO StoreId (lookup by source finds it, §3) |

`OrderDelivered` needs no leg: stock already left at dispatch.
The Returns legs are specified in §7 below — Returns (5010) has landed and
its events exist, so they are no longer TBD.

Event contracts: `src/Shared/Anaya.Shared.Contracts/Events.cs`
(`PosSaleCompleted` L187, `PosSaleVoided` L192, `OrderConfirmed` L224,
`OrderCancelled` L228, `OrderFulfilmentDispatched` L232). The doc comments
on those records already state the intended Inventory effect for every leg
above — the contracts were written for consumers that do not exist yet.

## 3. Pattern to copy (all verified in the existing code)

Per leg, one handler + one worker, mirroring the three existing consumers:

- Handler: `src/Services/Inventory/Anaya.Inventory.Application/Consumers/<Event>Handler.cs`,
  modelled on `ProductionRawMaterialIssuedHandler.cs`:
  idempotency via `_inbox.TryRecordAsync("<EventName>:{id}", tenant)` —
  redelivery is a no-op; handler saves its own transaction (inbox row +
  ledger/balance/reservation + outbox rows commit together); worker acks
  only on success, nacks with requeue on failure.
- Worker: `src/Services/Inventory/Anaya.Inventory.Infrastructure/<Event>ConsumerWorker.cs`,
  modelled on `ProcurementGoodsReceivedConsumerWorker.cs`: exchange
  `anaya.events`, queue `inventory.<event-kebab>`, routing key = event name,
  30s reconnect, never crashes the API.
- Tenant: worker sets `IOverrideableTenantProvider.OverrideTenantId` from
  `evt.TenantId` after `CreateScope()` (blueprint §7 pattern — the fix made
  for the GRN/receipt consumers, whose outbox rows would otherwise have
  carried the default tenant).
- No new outbox event is emitted for L1/L2/L5 stock-outs: the consume
  already emits `InventoryReservationConsumed`, and the stock-out mirrors
  the publisher's own event (same reasoning as the
  ProductionRawMaterialIssued handler's comment). L3 create emits
  `ReservationCreated` via the existing command handler.

Reservation plumbing already in place — no domain change needed:

- `StockReservation` (`Domain/StockReservation.cs`) already has
  `SourceType` constants `POS` / `B2B` / `OMS`, `SourceId`, `StoreId`
  (required), `Status` ACTIVE/RELEASED/CONSUMED/EXPIRED.
- `CreateReservationCommand` (SourceType must be POS/B2B/OMS, StoreId
  required, Qty > 0) serves L3.
- `ConsumeReservationCommand(Guid ReservationId)` serves L1/L5. It moves
  reserved → physical-out AND writes the ledger OUT row itself
  (`PostLedgerOnlyAsync(..., InventoryLedger.Out, ...)`). The consumer
  must NOT also call `PostOutAsync` or the sale would be double-counted.
- `ReleaseReservationCommand(Guid ReservationId)` serves L4.
- Both commands take a ReservationId, not a source — so each consumer
  resolves the reservation by `(SourceType, SourceId, SkuId)` via
  `IRepository<T>.ListAsync(predicate, ...)` (predicate queries exist on
  the base interface). The index for that lookup already exists:
  `InventoryDbContext` L197, `HasIndex(x => new { x.SourceType, x.SourceId })`.
  If a lookup finds no ACTIVE reservation, the leg must NOT silently
  succeed — see open points in §5.

## 4. The one decision needed (Babi)

**L3 — which store does an `OrderConfirmed` reservation belong to?**
`OrderConfirmed.StoreId` is nullable. `CreateReservationCommand` requires
a non-null StoreId, and a reservation against the wrong store silently
mis-posts stock in a multi-store deployment (the same reason the Production
store gap was fixed at source on 2026-12-04 instead of guessed).

Options:
- (a) Orders makes StoreId non-nullable on confirm (fulfilling store
  decided at confirm time) — cleanest, needs an Orders change.
- (b) Defer the reservation to fulfilment/allocate time, when the store is
  known — L3 drops out of this pass; L5 then consumes a reservation that
  L4/L3 never created unless allocation creates it.
- (c) Reserve against a per-channel default store — a guess with a config
  name on it; not recommended.

No other leg needs a decision: L1/L2 carry a non-null StoreId, L4/L5
recover the store from the reservation row found by source lookup.

## 5. Open points for the build (not decisions, just notes)

- L1, no reservation found: a sale whose reservation expired (or an
  offline sale completed after the reservation lapsed) has nothing to
  consume. Fall back to a direct `PostOutAsync` (ledger OUT + physical
  down, document type POS / document id SaleId, as
  `ProductionRawMaterialIssuedHandler` does) or fail loudly and nack?
  Recommend: post OUT directly and emit the same consumed event only if
  a reservation existed; log the fallback. Do not silently skip — the
  till and the ledger would then disagree.
- L2, reservation already CONSUMED: the stock is already out, so release
  is wrong — post a ledger IN row instead (document type POS /
  document id SaleId). If still ACTIVE, release it. Either way the void
  must be idempotent on the SaleId.
- L5 ordering: dispatch-consume fails if L3 never created the
  reservation (e.g. option (b) above, or confirm leg not yet run). The
  dispatch handler must treat "no ACTIVE reservation" as an error to
  nack/retry, not as a skip.
- L1/L2 BatchId: `PosSaleLineItem.BatchId` is nullable; consume/release
  work at reservation level, batch is informational unless batch-tracked
  SKUs need FIFO allocation — out of scope for this pass.
- Tests: mirror the existing consumer coverage — handler tests for
  redelivery no-op, consume/release per line, missing-reservation
  behaviour; DB-gated tests for the inbox + ledger commit. Exit-check
  additions: POS sale → Inventory stock down + reservation consumed;
  order confirm → reservation created; cancel → released; dispatch →
  consumed. These belong in the existing exit checks, not a new one.

## 6. What was checked while writing this spec

- Read `Events.cs` L170–L245 (all five event records + their doc comments).
- Read `ProductionRawMaterialIssuedHandler.cs` (stock-out pattern, inbox
  idempotency, no re-emit) and `ProcurementGoodsReceivedConsumerWorker.cs`
  (worker wiring, exchange/queue/routing).
- Read `ConsumeReservationCommand.cs` L38–100 (consume moves the balance
  and writes the ledger OUT row itself; takes ReservationId).
- Read `CreateReservationCommand.cs` (SourceType POS/B2B/OMS, StoreId
  required) and `StockReservation.cs` (SourceType/SourceId/StoreId).
- Read `InventoryDbContext.cs` L186–197 (source_type CHECK, (SourceType,
  SourceId) index).
- NOT verified: whether POS actually creates the reservation through
  Inventory's API at sale time (stated in the POS handover; not re-checked
  in code here). Returns event shapes HAVE now been read (Events.cs
  L241–281) — see §7.

## 7. Returns legs (added 2026-12-04 — Returns 5010 has landed)

Returns owns the return document: goods come back against a POS sale or an
order, sit in quarantine until inspected, and leave through exactly one
outcome — restock, exchange, refund or dispose. The event contracts
(`Events.cs` L241–281, doc comment L242–255) already state each intended
effect. `ReturnLineItem` carries the full disposition per line
(`QtyReturned` / `QtyRestocked` / `QtyDisposed` / `Condition`), so every
line-carrying event is a complete statement — no follow-up read is needed.

| # | Event (publisher) | Inventory effect | Payload already carries |
|---|---|---|---|
| L6 | `ReturnReceived` (Returns 5010) | Per line with `QtyReturned > 0`: post the goods back IN, then quarantine them (see trap below) | TenantId, ReturnId, ReturnNumber, SourceType, SourceId, StoreId (NULLABLE — see §7.1), Lines: SkuId, QtyReturned, QtyRestocked (= 0), QtyDisposed (= 0), Condition |
| L7 | `ReturnRestocked` (Returns 5010) | Per line with `QtyRestocked > 0`: release the quarantine (`ReleaseQuarantineCommand`) — hold lifts, available rises, no ledger row | TenantId, ReturnId, ReturnNumber, SourceType, SourceId, StoreId (nullable), Lines with final `QtyRestocked` |
| L8 | `ReturnDisposed` (Returns 5010) | Per line with `QtyDisposed > 0`: write the quarantined stock off (`DisposeQuarantinedStockCommand`) — physical down, ledger OUT `QUARANTINE_DISPOSAL` | TenantId, ReturnId, ReturnNumber, SourceType, SourceId, StoreId (nullable), Lines with final `QtyDisposed` |
| L9 | `ReturnExchanged` (Returns 5010) | Post the replacement out: `PostOutAsync(NewSkuId, StoreId, Qty)` — document type EXCHANGE / document id ReturnId. The returned goods' own disposition is covered by L6–L8 on the same return's lines. | TenantId, ReturnId, ExchangeId, SourceType, SourceId, StoreId (nullable), NewSkuId, Qty, PriceDifference |

`ReturnInspected` needs no leg: inspection is a decision, not a stock
movement — the movement happens at L7/L8. No event on close: closing is
bookkeeping, like Orders' close.

### 7.1 The trap L6 catches — quarantine alone is wrong for returns

`StockBalance.Quarantine(qty)` moves available → quarantined and FAILS if
`qty > Available()` (`StockBalance.cs` L238–251). It does NOT raise
physical stock. But a returned good is physically back in the store, and
the sale already took it out (L1 consumed the reservation and posted OUT).
So a plain `QuarantineStockCommand` call on L6 would fail whenever the SKU
has sold through, and would otherwise quarantine other available stock
instead of the returned goods. L6 must therefore be two steps in one
transaction: `PostInAsync` (ledger IN + physical up, document type RETURN
/ document id ReturnId, per line `QtyReturned`) and then
`QuarantineStockCommand` (same qty). Net after L6: physical up,
quarantined up, available unchanged — the goods are back, held for
inspection. L7 then releases the hold (available up, no ledger row —
correct, the IN already posted at receipt). L8 disposes
(`DisposeQuarantinedStockCommand` already posts the ledger OUT row itself,
so the consumer must NOT post a second OUT). The same no-double-post rule
as L1/L5 in §3 applies throughout.

### 7.2 StoreId — same decision class as §4, not a new invention

Every Returns event carries `StoreId` as NULLABLE, and
`QuarantineStockCommand` / `ReleaseQuarantineCommand` /
`DisposeQuarantinedStockCommand` all require a non-empty StoreId
(validators reject empty). The consumer cannot guess the store: the goods
are physically in exactly one store. Options, mirroring §4:
- (a) Returns makes StoreId non-nullable at receipt — cleanest, the
  receiving store is known when the goods arrive;
- (b) resolve the store from the source sale/order (SourceType + SourceId
  are on every event) — needs a cross-service read, for which no pattern
  exists yet.
The §4 pick for Orders likely settles the principle; if (a) is picked
there, (a) here follows. Until then L6–L9 are specified but unbuildable,
same as L3.

### 7.3 Legs that belong to other services (recorded, not built here)

- POS marks the original sale RETURNED on `ReturnReceived` — the sale is
  returned whatever the outcome (Events.cs L251–252). POS has no consumer
  infrastructure today (it consumes nothing), so this is a POS-side
  consumer to build, not an Inventory leg.
- Finance settles on `ReturnRefunded` (Amount, Method, SourceType,
  SourceId, StoreId nullable). Finance consumes nothing by design and the
  posting rules need the chart of accounts, structure only until the
  Phase 6 freeze (D-4) — so this leg waits for that freeze, like the
  `InvoiceMatched` / `OrderConfirmed` / `PosSaleCompleted` Finance
  consumers in `FINANCE_EXIT_CHECK.md` §0.
- Refund-cap note: the refund cap is enforced in Returns against a
  caller-declared `ReturnedValue` (see `RETURNS_EXIT_CHECK.md` §6) — the
  `ReturnRefunded.Amount` the Finance leg will settle is that same
  caller-declared value, not a price read from the return lines (lines
  carry no price). If Babi changes the cap to a stored value or a
  source-sale read, the Finance leg's amount source changes with it.

### 7.4 What was checked while writing §7

- Read `Events.cs` L241–281 (all six Returns records + doc comment).
- Read `QuarantineStockCommand.cs` (hold only, no ledger row; StoreId
  required), `ReleaseQuarantineCommand.cs` (hold lifts, no ledger row),
  `DisposeQuarantinedStockCommand.cs` (physical down + ledger OUT
  `QUARANTINE_DISPOSAL` written by the command itself).
- Read `StockBalance.cs` L238–267 (`Quarantine` fails above Available,
  never raises physical; `ReleaseQuarantined` fails above quarantined).
- Read `StockPostingService` (`PostInAsync` / `PostOutAsync` /
  `PostLedgerOnlyAsync` exist for the consumer to call directly).
- NOT verified: whether Returns actually emits these events with
  `QtyRestocked`/`QtyDisposed` zero on receipt and final on outcome
  (stated in the Events.cs doc comment; not re-checked in the emit sites).
