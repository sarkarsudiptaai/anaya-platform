# Inventory integration pass — spec (draft, 2026-12-04)

Status: **COMPLETE — L1–L13 + POS RETURNED consumer + leg reconciliation
BUILT** (L1–L5 Slice 1, L6–L10 Slice 2 part A, L11–L13 Slice 2 part B,
POS RETURNED + reconciliation Slice 2 part C, all 2026-12-19; Babi:
"keep implementing" / "move on"; decisions adopted as the spec's
recommendations, reversible). Nothing from this spec remains unbuilt.
What remains is live proof on Babi's machine (RabbitMQ + Postgres —
INVENTORY_EXIT_CHECK §2f–§2i, POS_EXIT_CHECK §6, and the per-service
sections named below) and the platform hardening owned elsewhere
(DLQ/backoff S-E12.1, scheduled reconciliation + Exceptions casing
S-E12.6, Finance/GST/Planning/Exceptions/Customer consumers behind their
own freezes).

POS RETURNED + reconciliation, as built (2026-12-19, part C):
- §7.3 POS leg: POS's first consumer. Queue `pos.return-received`,
  routing key `ReturnReceived`, tenant override from the event,
  inbox-idempotent (`ReturnReceived:{ReturnId}`), handler owns the
  transaction, ack/nack — mirroring the Inventory consumers exactly.
  Only `SourceType = POS_SALE` is POS's; ORDER (or any other) sources ack
  as a no-op with the inbox row kept. A POS_SALE return marks the sale
  RETURNED (COMPLETED → RETURNED; further partial returns stay RETURNED)
  and accumulates `sale_lines.qty_returned numeric(18,4) NOT NULL
  DEFAULT 0 CHECK (0 <= qty_returned <= qty)` (both SQL copies; ALTER for
  existing databases in POS_EXIT_CHECK §6; `SaleLineResponse` exposes
  `qtyReturned`). Duplicate SKUs aggregate; a SKU sold on several lines
  allocates across them in line order. Repeat-return guard: Returns does
  NOT validate against the source sale (verified at CreateReturn — the
  SourceId is never read), so the cumulative cap lives in this consumer:
  returned beyond sold (or a SKU never sold, a DRAFT/VOIDED sale, or an
  unknown sale) fails and nacks/requeues, mutating nothing — the
  disagreement stays visible rather than being silently acked. The
  Returns-side guard (checking cumulative returns against the source
  document at receipt) remains a recorded gap — it needs a cross-service
  read pattern that does not exist yet; see BUILD_NOTES.
- Leg reconciliation (S-E1.9): on-demand
  `GET /api/reconciliation/stock` (inventory.read, optional store/SKU
  scope) in Inventory. Per (SKU, store) pair: physical vs ledger
  projection, reserved vs ACTIVE reservations remaining, allocated vs
  APPROVED allocations, negative available, missing balance, and
  unresolvable adjustments — break rows carry both sides; empty =
  clean. ADJUSTMENT ledger rows store only Math.Abs(delta), so the sign
  is recovered exactly from the Inventory-owned source document
  (StockAdjustment.QtyDelta / cycle-count line variance, absolute
  quantities must agree) or the pair is reported
  UNRESOLVED_ADJUSTMENT, never silently clean. Boundary: quarantined
  qty is reported but not reconciled against open returns (Returns owns
  that document), sales↔stock is POS's side, in-transit stays the
  L12/L13 ledger pair. No scheduler pattern exists in Inventory and
  Exceptions has no consumer / Inventory no cross-service client, so
  scheduled runs + automatic case-raising are deferred to S-E12.6 —
  breaks return in the response. Scale: pages the tenant's
  balances/ledger/holds in memory (100-row pages, nothing truncated);
  set-based SQL is the S-E12.6 shape.
- Verification (this VM): full `Anaya.sln` Release 0 warnings 0 errors.
  `dotnet test` cannot run here, so POS + Inventory unit tests were
  executed through a reflection console harness: POS 189 pass / 8 fail,
  Inventory 196 pass / 8 fail (API-fixture and DB-gated tests not run by
  the harness). Every new part-C test passes (POS 9 handler + 3 domain,
  Inventory 8 reconciliation); the 16 failures are pre-existing in
  untouched areas (POS close-day expected-cash + validator property
  names; Inventory expire/allocation/quarantine/dispose/adjustment/
  cycle-count/ATP assertions — the same set parts A/B reported). NOT
  proven here: live RabbitMQ delivery to POS, Postgres persistence of
  `qty_returned`, EF translation of the reconciliation queries —
  POS_EXIT_CHECK §6 / INVENTORY_EXIT_CHECK §2i on Babi's machine.
- Stale-outbox warnings, consolidated for the whole pass — drain or
  discard pre-2026-12-19 outbox rows before first run, or these legs
  fail and requeue (hot-loop; no DLQ until S-E12.1): Orders
  OrderConfirmed without StoreId / OrderCancelled without WasConfirmed
  (L3/L4); Returns payloads with nullable StoreId and
  ReturnExchanged/ReturnRefunded without Lines (L6–L10); Procurement
  SupplierReturnCompleted without StoreId (L11); Warehouse transfer
  payloads without Lines (L12/L13). POS's ReturnReceived leg reads only
  fields whose shape never changed (SourceType/SourceId/Lines), so stale
  Returns rows are not a POS-side hazard — drain them for Inventory.
  Existing-database ALTERs, all in exit checks: stock_reservations
  qty_consumed (§2f), return_lines returned_value (RETURNS §5),
  supplier_returns store_id (PROCUREMENT §2b), sale_lines qty_returned
  (POS §6).

L11–L13, as built" below.
Remaining from the wider sweep, owned elsewhere: the POS RETURNED
consumer (§7.3) and leg reconciliation.

L11–L13, as built (2026-12-19):
- §8(i): `supplier_returns.store_id uuid NOT NULL` (both SQL copies),
  copied from the GRN at create; `SupplierReturnResponse` and
  `ProcurementSupplierReturnCompleted` carry non-nullable `StoreId`.
  Existing databases need the backfill ALTER in PROCUREMENT_EXIT_CHECK
  §2b before the new code runs; a legacy store-less return is refused at
  completion rather than emitting an empty store. Reporting does not
  consume this event (checked) — no change needed there.
- Cumulative cap at source: APPROVED + COMPLETED (non-DRAFT — the only
  other statuses; no cancelled state exists) returns against the
  GRN/SKU plus the new quantity must not exceed the GRN's accepted
  quantity. Checked at create AND at approve (DRAFTs don't count, and
  there is no draft delete/cancel, so counting drafts would let an
  abandoned draft block a correct return; two full-quantity drafts can
  be created, only the first approval passes, and after an approval a
  second full-quantity create is rejected). Handler-enforced like the
  other quantity caps — concurrent approvals can race; Inventory's
  negative-stock guard is the backstop (nack, never below zero).
- L11 consumer mirrors L1–L10 (queue
  `inventory.procurement-supplier-return-completed`): PostOut
  (SUPPLIER_RETURN/SupplierReturnId) from the event store, availability
  validated first, failure nacks.
- §8 lines fix: `WarehouseStockTransferDispatched` carries
  `Lines (SkuId, Qty)`, `WarehouseStockTransferReceived` carries
  `Lines (SkuId, QtyReceived)`, emitted from the transfer lines
  (dispatch pages past the 100-row ListAsync cap so no line is
  truncated). Reporting does not consume either event (checked).
- L12 PostOut per aggregated SKU from FromStoreId, L13 PostIn per
  aggregated SKU of QtyReceived into ToStoreId — document type TRANSFER,
  document id TransferId, document number the transfer number, movement
  TRANSFER_OUT / TRANSFER_IN (the existing transfer convention;
  `StockPostingService` gained an optional movement-type override,
  which also fixed the manual TransferStock API writing OUT/IN against
  its own documented convention and idempotency-replay lookup). Short
  receipt leaves the difference in neither store; no Inventory
  in-transit balance was invented (in-transit bucket is a later story)
  — the gap is explicit in INVENTORY_EXIT_CHECK §2h and
  WAREHOUSE_EXIT_CHECK §3b. Zero-received lines post nothing; no-lines
  payloads fail, never skip.
- Manual `TransferStock` fenced by documentation (command/DTO/controller
  XML docs + exit checks): direct adjustments only, no longer the
  transfer document's quantity leg. No code guard exists — the request
  carries no document reference to reject against, and an identical
  direct adjustment cannot be distinguished from a document-linked one;
  stated plainly rather than faked.
- Verification (this VM): full `Anaya.sln` Release 0 warnings 0 errors.
  `dotnet test` cannot run here, so Inventory/Procurement/Warehouse
  unit tests were executed through a reflection console harness:
  604 pass, 19 fail, 48 skip (DB-gated + API-fixture tests the harness
  cannot construct). Every new/changed L11–L13, cap and payload test
  passes; the 19 failures are pre-existing in untouched areas
  (Inventory expire/allocation/quarantine/dispose/adjustment/cycle-count/
  ATP assertions, Procurement invoice-match, Warehouse validator
  property names). Five broken assertions in the exact tests this slice
  touched were corrected (seed GRN/stock rows polluting outbox/ledger
  emptiness assertions) and the manual-transfer movement fix turns its
  success test green. NOT proven here: live RabbitMQ delivery, Postgres
  persistence of `store_id`, EF translation of the cap queries —
  INVENTORY_EXIT_CHECK §2h / PROCUREMENT_EXIT_CHECK §2b /
  WAREHOUSE_EXIT_CHECK §3b on Babi's machine.
- Stale-outbox warning: pre-2026-12-19
  `ProcurementSupplierReturnCompleted` payloads have no StoreId (reads
  as empty → L11 fails and requeues) and pre-change Warehouse transfer
  payloads have no Lines (reads as null → L12/L13 fail and requeue).
  Drain or discard stale Procurement/Warehouse outbox rows before first
  run. The hot-loop limit below applies unchanged.

L6–L10, as built (2026-12-19):
- §7.2(a): Returns refuses a return with a missing/empty StoreId at
  receipt; every Returns event carries non-nullable `StoreId`. The
  `returns.store_id` column stays nullable for pre-rule rows; an outcome
  on a legacy store-less return is refused rather than emitting an
  empty store.
- §7 option (i): `ReturnExchanged` and `ReturnRefunded` now carry the
  final returned `Lines`; CreateExchange and ProcessRefund guard every
  line fully accounted (`QtyRestocked + QtyDisposed = QtyReturned`)
  exactly as MarkRestocked does, rejecting otherwise — no stranded
  quarantine.
- Refund cap (D-A9): `return_lines.returned_value numeric(18,2) NOT NULL
  DEFAULT 0 CHECK (returned_value >= 0)` stores the price snapshot per
  line at receipt (both SQL copies); the cap is the lines' stored total,
  cumulative across non-FAILED refunds. `CreateRefundRequest.ReturnedValue`
  is retired — a stale client still sending it is ignored, the stored
  cap wins. Existing databases need the ALTER in RETURNS_EXIT_CHECK §5.
- Consumers mirror L1–L5 exactly (inbox-idempotent, tenant override from
  the event, handler-owns-transaction, ack/nack, queues
  `inventory.return-received` / `-restocked` / `-disposed` / `-exchanged`
  / `-refunded`, routing key = event name, no generic base): L6 PostIn
  (RETURN/ReturnId) then quarantine, one transaction; L7 releases
  restocked AND disposes disposed (mixed 7/3); L8 disposes; L9 = L7
  disposition + PostOut replacement (EXCHANGE/ReturnId), availability
  judged after the restock release; L10 = L7 disposition only (money is
  Finance's). Dispose writes its single ledger OUT
  (QUARANTINE_DISPOSAL/ReturnId) — no double-post. Duplicate SKUs are
  aggregated; every SKU is validated before any movement, so a failure
  mutates nothing and nacks. `StockBalanceRepository` lookups now check
  tracked rows first, so L6 can quarantine on a balance PostIn just
  created in the same transaction.
- Verification (this VM): touched projects + test projects 0 warnings
  0 errors; full-solution result in BUILD_NOTES. `dotnet test` cannot
  run here, so the unit tests of Inventory/Returns/Reporting were
  executed through a reflection console harness: 470 pass, 14 fail —
  every new/changed L6–L10, guard and cap test passes; the 14 failures
  are in untouched areas (Inventory transfer/allocation/adjustment/
  cycle-count/expire/ATP assertions, Returns validator CustomerId +
  ListReturns cases, Reporting forecast) and pre-date this slice.
  NOT proven here: live RabbitMQ delivery, Postgres persistence of
  `returned_value`, EF translation — INVENTORY_EXIT_CHECK §2g /
  RETURNS_EXIT_CHECK §7 on Babi's machine.
- Stale-outbox warning: pre-2026-12-19 Returns outbox payloads have a
  nullable StoreId (reads as empty → L6–L10 fail and requeue) and
  `ReturnExchanged`/`ReturnRefunded` have no Lines (reads as null →
  L9/L10 fail and requeue). Drain or discard stale Returns outbox rows
  before first run. The hot-loop limit below applies unchanged.

Adopted decisions, as built:
- L1/L2 (§5 option (i)): POS creates no reservation, so
  `PosSaleCompleted` posts OUT directly per line (document type POS,
  document id SaleId, invoice number, batch) and `PosSaleVoided` posts
  back IN. No reservation, no re-emit, inbox-idempotent per SaleId.
- §4(a): Orders refuses to confirm without a fulfilling store
  ("fulfilling store required"); `OrderConfirmed.StoreId` is now
  non-nullable `Guid`. The Order entity/DB column stays nullable for
  drafts; the guard is at confirm. L3 reserves B2B per SKU (duplicate
  SKUs aggregated) against that store.
- L4 (§5): `OrderCancelled` now carries `WasConfirmed`. Draft cancel →
  success no-op (inbox still recorded); confirmed cancel → release the
  ACTIVE reservations' remaining holds; confirmed but none found →
  failure (nack/retry), never a silent skip.
- L5 (§5 option (i)): partial consume. `StockReservation.Qty` stays the
  original quantity; new `QtyConsumed` accumulates, `RemainingQty =
  Qty − QtyConsumed`, status CONSUMED at zero remaining. Release/expire
  lift the remaining quantity only. `ConsumeReservationCommand` takes an
  optional Qty (null = remaining; API `POST /api/reservations/{id}/consume?qty=`).
  Dispatch consumes per SKU across ACTIVE reservations, ledger OUT +
  `InventoryReservationConsumed` per slice, no double-post.
- DDL: `stock_reservations.qty_consumed numeric(18,4) NOT NULL DEFAULT 0
  CHECK (qty_consumed >= 0 AND qty_consumed <= qty)` in
  `sql/06_inventory.sql` (and the identical anaya-complete copy).
  Existing databases need the ALTER in INVENTORY_EXIT_CHECK.md §2f.
- Workers: five new consumer workers mirroring the GRN worker (exchange
  `anaya.events`, queues `inventory.pos-sale-completed`,
  `inventory.pos-sale-voided`, `inventory.order-confirmed`,
  `inventory.order-cancelled`, `inventory.order-fulfilment-dispatched`,
  routing key = event name, tenant override from the event, ack on
  success, nack/requeue on failure). No generic base extracted —
  duplication matching the existing pattern, deliberately.

Verification level (2026-12-19, this VM): full `Anaya.sln` Release build
0 errors (only 4 NU1900 offline-NuGet warnings on Pricing); every touched
project 0 warnings 0 errors. `dotnet test` cannot run in this VM, so the
new handler/domain/validator tests were executed through a reflection
console harness instead: 24/24 checks passed (15 new/changed L1–L5 +
Orders tests, 9 neighbours incl. two pre-existing broken assertions
fixed). NOT proven here: live RabbitMQ delivery, Postgres persistence of
`qty_consumed`, EF query translation of the reservation lookups — those
are INVENTORY_EXIT_CHECK.md §2f / POS §6 / ORDERS §6 on Babi's machine.
Known limits carried: a permanently-failing event (e.g. L3 confirm
before any GRN) nacks/requeues in a hot loop — no DLQ/backoff exists in
the worker pattern; pre-2026-12-19 outbox payloads deserialize with
`WasConfirmed=false` / `StoreId=Guid.Empty`, so drain or discard stale
OrderConfirmed/OrderCancelled rows before first run.

Original spec status (2026-12-04, kept for the record): SPEC ONLY.
Owner decisions then needed: §4 store pick (settles §7.2 too), L5 partial
consume vs per-fulfilment reservations (§5), L4 draft-cancel payload
(§5), L9/L10 disposition lines on exchange/refund events (§7), and
the L11–L13 payload fixes (§8, added 2026-12-13).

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
| L1 | `PosSaleCompleted` (POS 5008) | Stock out per line — POS creates no reservation today (verified 2026-12-12), so direct `PostOutAsync` unless POS gains reservation creation; see §5 L1 note | TenantId, SaleId, InvoiceNumber, StoreId (non-null), TillId, DaySessionId, GrandTotal, Lines: SkuId, Qty, BatchId? |
| L2 | `PosSaleVoided` (POS 5008) | Stock back: post ledger IN per line (release-reservation branch only if POS gains reservation creation, §5) | TenantId, SaleId, InvoiceNumber, StoreId (non-null), GrandTotal, Lines: SkuId, Qty, BatchId? |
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

- L1, no reservation found — VERIFIED 2026-12-12: this is not the edge
  case, it is the only case today. POS never creates a reservation:
  no `HttpClient`, no reservation call anywhere in `Services/Pos`
  (grep `reserv|HttpClient` hits only doc comments), and
  `CompleteSaleCommand` only emits `PosSaleCompleted`. The frontend
  makes no reservation call either. So L1 as written (consume the POS
  reservation) has nothing to consume on every sale. Two honest shapes:
  (i) L1 posts OUT directly per line (`PostOutAsync`, document type POS
  / document id SaleId, as `ProductionRawMaterialIssuedHandler` does)
  and L2 posts IN directly — no reservation involved, matching how a
  walk-in till actually works; or (ii) POS gains a reservation-creation
  call at draft/line-add time so L1/L2 consume/release as first written
  — holds stock for every open draft, including abandoned ones, until
  expiry. Recommend (i): simpler, no new cross-service call, and the
  ATP check at completion already guards oversell. Either way, do not
  silently skip — the till and the ledger would then disagree. The
  exit-check line "POS sale → reservation consumed" changes to
  "POS sale → stock down, ledger OUT" under (i).
- L2, reservation already CONSUMED: the stock is already out, so release
  is wrong — post a ledger IN row instead (document type POS /
  document id SaleId). If still ACTIVE, release it. Either way the void
  must be idempotent on the SaleId.
- L5 ordering: dispatch-consume fails if L3 never created the
  reservation (e.g. option (b) above, or confirm leg not yet run). The
  dispatch handler must treat "no ACTIVE reservation" as an error to
  nack/retry, not as a skip.
- L5 partial dispatch — VERIFIED 2026-12-12, spec as first written is
  WRONG for split fulfilments: `DispatchFulfilmentCommand` explicitly
  allows several fulfilments to split one order line ("Several
  fulfilments may split one order line"), each emitting
  `OrderFulfilmentDispatched` with only that fulfilment's quantities.
  But `StockReservation.Qty` is immutable and `Consume()` /
  `ConsumeReservationCommand` consume the WHOLE reservation — there is
  no partial-consume path. L3 creates one reservation per order line at
  full ordered qty, so a first partial dispatch (order 10, dispatch 4)
  would post all 10 out, and the second dispatch (6) would find no
  ACTIVE reservation and nack forever. The pass therefore needs one of:
  (i) partial consume on the reservation (reduce Qty, stay ACTIVE until
  zero; ledger OUT per dispatched qty) — domain + command change in
  Inventory; or (ii) L3 creates reservations per fulfilment at
  allocate/pack time instead of per order line at confirm — changes
  when stock is held. Recommend (i): the hold should start at confirm,
  and partial consume is also what a partial cancel would need.
- L4 draft cancel — VERIFIED 2026-12-12: `CancelOrderCommand` accepts
  DRAFT orders and emits `OrderCancelled` with lines exactly as for a
  CONFIRMED/ALLOCATED cancel; the event carries no prior status. A
  draft was never confirmed, so L3 never created a reservation —
  "no ACTIVE reservation" is the CORRECT outcome here, not an error.
  But §3's rule (never silently succeed) exists for the confirmed
  case where L3 has not run yet or failed. The consumer cannot tell
  the two apart from the payload: nack/retry poisons the queue on
  every draft cancel; silent skip can strand a real reservation.
  Fix at source, same principle as §4(a): `OrderCancelled` should
  carry whether the order had been confirmed (or the prior status),
  or Orders should not emit it for drafts. Until then L4 cannot be
  built safely either.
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
- VERIFIED 2026-12-12: POS does NOT create a reservation through
  Inventory's API at sale time — no reservation call exists in
  `Services/Pos` or the frontend; `CompleteSaleCommand` only emits
  `PosSaleCompleted`. See the L1 note in §5 for what that changes.
  Returns event shapes HAVE now been read (Events.cs L241–281) — see §7.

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
| L7 | `ReturnRestocked` (Returns 5010) | Per line: release the quarantine for `QtyRestocked` (`ReleaseQuarantineCommand`, no ledger row) AND dispose the `QtyDisposed` portion (`DisposeQuarantinedStockCommand`) — see mixed-disposition note below | TenantId, ReturnId, ReturnNumber, SourceType, SourceId, StoreId (nullable), Lines with final `QtyRestocked` + `QtyDisposed` |
| L8 | `ReturnDisposed` (Returns 5010) | Per line with `QtyDisposed > 0`: write the quarantined stock off (`DisposeQuarantinedStockCommand`) — physical down, ledger OUT `QUARANTINE_DISPOSAL` | TenantId, ReturnId, ReturnNumber, SourceType, SourceId, StoreId (nullable), Lines with final `QtyDisposed` |
| L9 | `ReturnExchanged` (Returns 5010) | Post the replacement out: `PostOutAsync(NewSkuId, StoreId, Qty)` — document type EXCHANGE / document id ReturnId. PLUS the returned goods' disposition — which today NO event carries; see stranded-quarantine note below | TenantId, ReturnId, ExchangeId, SourceType, SourceId, StoreId (nullable), NewSkuId, Qty, PriceDifference — NO returned lines |
| L10 | `ReturnRefunded` (Returns 5010) | Returned goods' disposition only (release restocked portion, dispose disposed portion, as L7). The money leg is Finance's (§7.3); this Inventory leg was missing from the spec until 2026-12-12 | TenantId, ReturnId, RefundId, SourceType, SourceId, StoreId (nullable), Amount, Method — NO returned lines |

`ReturnInspected` needs no leg: inspection is a decision, not a stock
movement — the movement happens at L7/L8. No event on close: closing is
bookkeeping, like Orders' close.

Mixed disposition (verified in the emit sites 2026-12-12):
`MarkRestockedCommand` allows a mixed outcome — every line fully
accounted (`QtyRestocked + QtyDisposed = QtyReturned`), total restocked
> 0, disposed portion may also be > 0 — and emits only
`ReturnRestocked`, carrying both final quantities per line.
`MarkDisposedCommand` is stricter: any restocked quantity at all
rejects it. So a return of 10 with 7 restocked / 3 disposed produces
exactly one event, and an L7 that only releases quarantine would leave
the 3 disposed units quarantined forever — no `ReturnDisposed` ever
follows. L7 must therefore do both movements per line in one
transaction: release `QtyRestocked`, dispose `QtyDisposed`. L8 stays
as written for the all-disposed case.

Stranded quarantine on exchange/refund (verified at the emit sites
2026-12-12 — this corrects the earlier L9 claim that L6–L8 cover the
returned goods): the return lifecycle is single-outcome
(RECEIVED → UNDER_INSPECTION → RESTOCKED / EXCHANGED / REFUNDED /
DISPOSED → CLOSED), and `MarkRestocked` / `MarkDisposed` both require
UNDER_INSPECTION. `CreateExchangeCommand` and `ProcessRefundCommand`
move the return to EXCHANGED / REFUNDED without checking that lines
are fully accounted (`QtyRestocked + QtyDisposed = QtyReturned` is
guarded only by the restock/dispose commands) and emit
`ReturnExchanged` / `ReturnRefunded` with no returned lines at all.
So on either outcome the goods L6 quarantined can never leave
quarantine: no later restock/dispose is possible, and no event tells
Inventory the disposition. Physical stays up, quarantined stays up,
available is never restored and damaged goods are never written off.
Fix options: (i) add `Lines` (ReturnLineItem list) to
`ReturnExchanged` and `ReturnRefunded`, guard fully-accounted lines
in both handlers exactly as MarkRestocked does, and let L9/L10 do
the L7 disposition movements (L9 additionally posts the replacement
out) — contract + guard change, mirrors L7; (ii) split disposition
from money/exchange outcome in the state machine — larger change;
(iii) Inventory assumes all returned goods restock on exchange/refund
— a guess, wrong for damaged goods, not recommended. Recommend (i).
Until then L9/L10 are specified but unbuildable, same as L3/L6–L8.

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
  returned whatever the outcome. BUILT 2026-12-19 (Slice 2 part C,
  S-E1.8) as POS's first consumer — as-built detail in the status header.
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
- VERIFIED 2026-12-12 at the emit sites: `CreateExchangeCommand` and
  `ProcessRefundCommand` neither guard fully-accounted lines nor carry
  returned lines on `ReturnExchanged` / `ReturnRefunded`, and the
  single-outcome lifecycle blocks any later restock/dispose — the
  stranded-quarantine gap recorded under the L6–L10 table. Also
  verified the same day: split fulfilments vs whole-reservation
  consume (L5) and draft-cancel emitting `OrderCancelled` with no
  prior status (L4), both in §5.
- VERIFIED 2026-12-12 at the emit sites: `ReturnLine.Create` never sets
  `QtyRestocked`/`QtyDisposed` (decimal defaults, 0), and
  `CreateReturnCommand` emits `ReturnReceived` with
  `ReturnHelpers.ToLineItems(lines)` — zero on receipt, as contracted.
  `MarkRestockedCommand` / `MarkDisposedCommand` both guard
  `QtyRestocked + QtyDisposed = QtyReturned` on every line before
  emitting, so outcome events carry final quantities. The one asymmetry
  found is the mixed-disposition case recorded under the L6–L9 table.

## 8. Supplier-return and warehouse-transfer legs (added 2026-12-13; BUILT 2026-12-19, Slice 2 part B — as-built detail in the status header)

Found by sweeping every event contract against every consumer worker:
`Events.cs` defines 124 events (128 records minus 4 line-item records);
22 consumer workers exist (Pricing 1, Inventory 3, Reporting 18),
covering 21 distinct events (`ProcurementGoodsReceived` is consumed
twice). Most of the other 103 need no leg — they are informational, or
their consumer is deliberately deferred with the reason recorded in
the contract header (Finance posting rules to the Phase 6 freeze, GST
tax rules, Planning actuals rule, Exceptions detection rules, Customer
earn rule). Two operational stock movements are NOT in that class and
were missing from this spec:

| # | Event (publisher) | Inventory effect | Payload problem |
|---|---|---|---|
| L11 | `ProcurementSupplierReturnCompleted` (Procurement 5004) | Stock out: `PostOutAsync(SkuId, StoreId, Qty)`, document type SUPPLIER_RETURN / document id SupplierReturnId | NO StoreId — not on the event, not on the `SupplierReturn` entity |
| L12 | `WarehouseStockTransferDispatched` (Warehouse 5007) | Stock out of FromStoreId per line (or hold in-transit) | NO lines at all — no SkuId/Qty on the event |
| L13 | `WarehouseStockTransferReceived` (Warehouse 5007) | Stock in to ToStoreId per received line | NO lines — short receipts (`QtyReceived < Qty`) are invisible to Inventory |

L11 detail (verified at the emit site 2026-12-13):
`CompleteSupplierReturnCommand` emits TenantId, SupplierReturnId,
GoodsReceiptId, SkuId, Qty — the contract header (Events.cs L47–49)
and the domain comment both say the stock movement is Inventory's,
but Inventory has no such consumer, so completing a supplier return
leaves physical stock overstated forever. The store is knowable at
source: `CreateSupplierReturnCommand` already loads the GRN (which
carries a non-null StoreId) and caps Qty at the GRN's accepted
quantity for the SKU, so the goods being returned are exactly goods
L-GRN posted into that store. Fix options, same principle as §4(a):
(i) copy StoreId from the GRN onto `SupplierReturn` at create (one
column) and onto the event — recommend; (ii) Inventory resolves the
store from its own GRN ledger rows (DocumentType GRN, DocumentId =
GoodsReceiptId, SkuId) — works only if the GRN leg ran, and breaks
silently if it did not. One more guard the build needs either way:
the create cap is per return, not cumulative — two returns of the
full accepted quantity both pass, so L11's stock-out can exceed what
was posted in and will fail on negative stock. Cap cumulatively in
Procurement (sum of non-DRAFT returns against the GRN line) or let
L11 nack; recommend the cumulative cap at source.

L12/L13 detail (verified 2026-12-13): both Warehouse transfer
commands state "moves no stock by itself — Inventory owns
quantities", and the events carry only TransferId, TransferNumber,
FromStoreId, ToStoreId. The lines (SkuId, Qty, QtyReceived) exist on
`StockTransferLine` but never leave Warehouse. Today quantities move
only if an operator separately calls Inventory's `TransferStock`
API — a second, unlinked entry that can be skipped, duplicated, or
typed with different quantities, and a short receipt has no
representation at all (the shortfall is recorded in Warehouse as an
Exceptions concern, but Inventory would still show it at the source
or destination depending on what was typed). Fix: add lines to both
events (`SkuId, Qty` on dispatch; `SkuId, QtyReceived` on receipt),
then L12 posts out of FromStoreId and L13 posts in to ToStoreId —
the gap between them is genuine in-transit stock, and a short
receipt leaves the difference out of both stores until Exceptions
resolves it, which is the honest state. The alternative, one
transfer posting at receipt only, keeps stock sellable at the source
while it is on a truck; not recommended. Once L12/L13 land, the
manual `TransferStock` API remains for direct adjustments but is no
longer the transfer document's quantity leg — the exit check should
say so, or the double-entry path stays open.

Not legs, checked and closed 2026-12-13: `WarehousePutawayCompleted`
(GRN leg already posted the stock; putaway is location work) and
`WarehousePickCompleted` (stock leaves at L5 dispatch, not at pick)
need no Inventory consumer. `ProductionWorkOrder*` → Planning is a
recorded deferral (Planning header, Events.cs L461–466), not a gap
in this pass.
