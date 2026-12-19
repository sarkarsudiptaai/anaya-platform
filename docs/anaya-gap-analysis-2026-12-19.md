# Anaya ERP — Gap Analysis Synthesis

**Date:** 2026-12-19 · **Type:** synthesis of four read-only audits; no code changed, nothing run live in this synthesis
**Sources:**
[01 POS lifecycle](anaya-gap-parts/01-pos-lifecycle.md) ·
[02 Inventory / delivery / handheld](anaya-gap-parts/02-inventory-delivery-handheld.md) ·
[03 Domain-agnostic + modules](anaya-gap-parts/03-domain-modules.md) ·
[04 Frontend](anaya-gap-parts/04-frontend.md)

**Headline:** 212 raw gaps deduplicate to **139 canonical gaps — 21 Critical, 65 High, 47 Medium, 6 Low** (maths in §3, register in §4). Anaya is a well-structured, retail-shaped, record-and-state-machine platform with a genuinely good online sale core and stock kernel — but it is **not yet a till system and not yet an ERP**: a completed sale does not move stock, price/tax/discount are client-supplied, actor/approver identity is spoofable, there is no master-data sync to devices, offline sales can silently vanish, Finance/GST compute and post nothing, delivery has no address/POD/billing, handheld is a responsive till rather than a device platform, and the frontend covers ≈8% (weighted) of the 182-screen R6 inventory. None of this is hidden in the codebase — exit checks and the L1–L13 spec state plainly what does not move yet. The gap is breadth and integration legs, not honesty or basic structure.

---

## 1. Executive verdict (SME + architect)

### 1.1 What is genuinely strong — keep

- **Sale core invariants.** Totals always derived from lines, never typed (`Sale.cs:110-123`); expected cash computed by the service with overpayment capped as change (`CloseDaySessionCommand.cs:85-115`); sale requires an OPEN day session; idempotency-key replay returns the original sale; void never deletes and needs a second person *in shape*; charged price stands after a master change; outbox events carry lines so Inventory needs no follow-up read (`Events.cs:187-193`).
- **Stock kernel.** `StockBalance` buckets (Physical/Reserved/Allocated/Quarantined) with ATP = P−R−A−Q, holds that never break reservations, negative stock impossible by construction, append-only quantities-only ledger, and an inbox-idempotent GRN consumer (ledger + balance + outbox in one transaction) that is the correct template for legs L1–L13.
- **Architecture discipline.** 17 services + Gateway, PostgreSQL per service, CQRS from day one, outbox/inbox with relay, tenant query filters, JWT permission checks per endpoint, 124 event contracts, and a large test estate (e.g. Finance 288, Procurement 276, Orders 263, POS 191 claimed; DB tests skip without a live database, so these are code-evidence, not run-evidence).
- **Frontend day loop.** The POS sell/return/close-day loop, stock receive/check, and Catalog masters are real, with honest demo labelling, plain-language guard errors, ATP working shown in words, idempotent offline replay, and frozen integration seams (`INTEGRATION_POINTS.md`).
- **Honest deferral records.** Exit checks, the integration-pass spec, and the Reporting design spec name what is unbuilt (L1–L13, named out-of-scope KPIs, placeholder vendors). This audit found almost no place where code claims a capability it does not have.

### 1.2 Why it is not yet a till system

A till system must answer, for every rupee and unit: *who* rang it, on *which enrolled device*, at *what server-determined price and tax*, against *what stock*, into *which drawer ledger*, proven by *which frozen Z record*, surviving *offline* without loss. Today: actor/approver GUIDs come from the request body (G-005); any till/store GUID is trusted (G-022); price, discount and tax rate are accepted from the client (G-006) with a silent 0% GST fallback (G-007); completion deducts no stock and ATP is a frontend check (G-001); expected cash ignores refunds/payouts/drops and the count is not blind (G-008); there is no shift, hold/recall, X/Z report, or customer/loyalty at the till (G-025, G-028, G-034, G-016); offline sales sit in `localStorage` with best-effort writes and no PWA shell (G-009), sync resolution changes nothing (G-010), and no price/catalogue/tax delta ever reaches the device (G-011). In the words of audit 01: a determined cashier with API access can sell at any price, discount 100%, void with a fabricated approver, and close a till that reconciles to a wrong expected figure.

### 1.3 Why it is not yet an ERP

An ERP must close the loops source→pay, order→cash, plan→make, and record→report with money and stock agreeing. Today only **22 consumer workers** exist (Pricing 1, Inventory 3, Reporting 18) covering 21 of 124 events. Every other stock-moving document emits an event nobody consumes (G-001…G-004). Finance has no posting rules and GST computes no tax (G-014, G-015), so sales, GRNs, matches and refunds never become journals, payables, ITC or filings. Orders can deliver and close with no tax invoice, payment or COD record (G-013), no address/slot/POD (G-047, G-017). Planning forecasts are typed, replenishment creates nothing (G-072, G-044); Exceptions detects nothing and approval applies nothing (G-073); Integration's webhook dispatcher is log-only and never called (G-074). Configurability is master-data rows only — no custom attributes, workflow engine, tenant config/flags, numbering service, approval chains or industry templates (§6) — so a second industry or tenant with different process is a code change. The frontend has no screens at all for 11 of 17 services (7 covered + 15 partial of 182 R6 screens).

### 1.4 The one-sentence sequencing implication

**Truth chain before breadth:** identity/actor trust (G-005) and the Inventory legs L1–L13 (G-001…G-004) first — everything else (ATP, replenishment, valuation, margin, KPIs) is computed against stock that selling never reduces — then server price/tax authority with master sync (G-006, G-007, G-011), durable offline (G-009, G-010), the cash-control package (G-008, G-025, G-034), and the money chain (G-013…G-015). Frontend module screens (§5, audit 04 §5) proceed module-by-module behind those foundations, starting with live/demo semantics (G-012) and the identity shell (G-005).

---

## 2. Lifecycle diagrams (text) — present / partial / missing per stage

Legend: **[PRESENT]** built and evidenced · **[PARTIAL]** structure/record-only/narrow · **[MISSING]** no code found. Gap IDs are canonical (§4).

### 2.1 POS lifecycle

```
Device enrolment ──► Day open ──► Shift sign-on ──► Scan/search ──► Price+tax+promo
   [MISSING]         [PARTIAL]      [MISSING]        [PARTIAL]       [PARTIAL]
   G-022             G-023,G-024    G-025            G-087,G-019     G-006,G-007,G-026
        │                │                                          │
        ▼                ▼                                          ▼
   Master sync      Customer/loyalty ──► Hold/recall ──► Split tender ──► Complete
     [MISSING]         [MISSING]          [MISSING]       [PARTIAL]      [PARTIAL]
     G-011             G-016              G-028           G-029,G-030    stock: G-001
        │                                                              │
        ▼                                                              ▼
   Offline queue ──► Sync/conflict ──► Receipt ──► Void/line-void ──► Return/exchange
     [PARTIAL]         [PARTIAL]        [PARTIAL]    [PARTIAL]          [PARTIAL]
     G-009             G-010            G-035        G-031,G-032        G-033
        │
        ▼
   Cash movements ──► Day close ──► X/Z report ──► Settlement/GL/GST feed
     [MISSING]         [PARTIAL]      [MISSING]       [MISSING]
     G-008             G-008,G-024    G-034           G-013,G-014,G-015
```

Present core: day open/close shape, draft→lines→payments→complete→void, derived totals, computed expected cash, wedge scan, offline queue panel. Missing shell: provisioning, shift, hold, Z, drawer/peripherals, master sync, stock effect.

### 2.2 Inventory sync: server → store → POS (and back)

```
HO masters (Catalog/Pricing/Tax/Customer)
   │  delta sync + ack + price-book version        [MISSING] G-011
   ▼
Store assortment / allocation plan                 [PARTIAL] G-042,G-046
   │  allocation document (single-SKU, teleports)  [PARTIAL] G-042
   ▼
Dispatch ──► In-transit bucket ──► Store receipt confirmation
 [MISSING]     [MISSING]             [MISSING]     G-004,G-042
   │
   ▼
GRN receipt ──► QC ──► Stock-in (batch)            [PRESENT] GRN consumer; batch qty [MISSING] G-043
   │
   ▼
ATP buckets P-R-A-Q ──► POS ATP check (frontend)   [PRESENT] kernel / [PARTIAL] enforcement G-001
   │
   ▼
Sale complete ──► Stock-out L1 / Void restock L2   [MISSING] G-001
Order confirm ──► Reserve L3 / Cancel L4 / Dispatch consume L5  [MISSING] G-001
Return receipt ──► Quarantine L6 ──► Restock/dispose L7-L10     [MISSING] G-002
Supplier return ──► Stock-out L11                  [MISSING] G-003
Transfer dispatch/receipt ──► Out/in L12/L13        [MISSING] G-004
   │
   ▼
Cycle count / adjustment ──► Ledger ──► Valuation/COGS ──► Replenishment signal
   [PARTIAL] G-045,G-091        [PRESENT]   [MISSING] G-067   [MISSING] G-044
```

Only three inbound legs exist (GRN, production receipt, raw-material issue). Every outbound/return/transfer leg is spec-only, so ATP never falls from selling and replenishment has no truthful signal.

### 2.3 Billing + delivery cycle

```
Order capture ──► Confirm (credit gate) ──► Allocate ──► Pick ──► Pack
  [PRESENT]         [PARTIAL] G-001,G-047    [PARTIAL]    [PARTIAL] [MISSING]
  shape             reserves nothing        G-095        G-018     carton G-018
      │
      ▼
Dispatch ──► Challan/e-way/label/manifest ──► In transit ──► POD ──► Partial/refused
 [PARTIAL]     [MISSING] G-049               [PARTIAL]      [MISSING] [MISSING]
 status only                                  tracking no.   G-017     G-048
      │                                                              │
      ▼                                                              ▼
Tax invoice ──► Payment/COD ──► Courier settlement ──► Failed/RTO ──► Returns pickup
 [MISSING]      [MISSING]       [MISSING]              [PARTIAL]      [MISSING]
 G-013          G-013           G-050                  G-017          G-094
      │
      ▼
GL posting / GST ledger / credit release           [MISSING] G-014,G-015
```

The order spine is modelled twice (order/fulfilment status and warehouse pick) with no link and no stock truth under either. Billing exists only at the till.

### 2.4 Handheld flows

```
Device enrolment ──► Scanner abstraction ──► Task queue ──► Offline shell/queue
   [MISSING]           [MISSING]              [MISSING]      [PARTIAL: POS sale only]
   G-022               G-019                  G-097          G-009
        │
        ├─► Scan-to-sell (wedge)        [PRESENT] till scan-to-bill
        ├─► Scan-to-receive GRN         [MISSING] G-051
        ├─► Scan-to-count               [MISSING] G-045
        ├─► Scan-to-pick / dispatch     [MISSING] G-018
        ├─► Scan price-check            [MISSING] G-052
        ├─► Label print                 [MISSING] G-053
        └─► Deduct/reserve while scanning [MISSING] G-001
```

What exists is a decent till. What does not exist is the handheld estate around it: device identity, camera/Bluetooth scanning, scan-driven stock workflows, labels, and the PWA foundations (manifest, service worker, IndexedDB) the responsive-web decision depends on.

---

## 3. Deduplication maths (raw → canonical, honestly)

### 3.1 Raw counts as audited

| Part | Scope | Critical | High | Medium | Low | Total |
|---|---|---:|---:|---:|---:|---:|
| 01 | POS lifecycle (POS-01…35) | 8 | 18 | 7 | 2 | 35 |
| 02 | Inventory/delivery/handheld (INV/DEL/HH) | 8 | 17 | 11 | 2 | 38 |
| 03 | Domain + modules (DOM 16 + MOD 79) | 9 | 37 | 42 | 7 | 95 |
| 04 | Frontend (FE-01…44) | 10 | 20 | 12 | 2 | 44 |
| **Raw total** | | **35** | **92** | **72** | **13** | **212** |

### 3.2 Merge rule

Two raw gaps were merged into one canonical gap only where they describe **the same missing capability from different audit angles** (e.g. the same unbuilt leg seen from POS, Inventory and module audits; the same offline queue seen from POS, handheld and frontend audits; the same customer-linking hole seen from till and frontend audits). Related-but-distinct layers were **kept separate** (e.g. pricing rules engine G-058 vs promotions-at-till G-026 vs Pricing screens G-021; tax determination G-007 vs GST ledger G-015 vs GST filing G-069). Canonical severity = **maximum** severity among merged sources. Every raw source ID appears **exactly once** in the register's Sources column — verified programmatically when this document was assembled (set equality against all 212 expected IDs, no duplicates, no omissions) and re-verifiable by grep (§8).

### 3.3 Canonical counts

| | Critical | High | Medium | Low | Total |
|---|---:|---:|---:|---:|---:|
| Raw | 35 | 92 | 72 | 13 | 212 |
| **Canonical** | **21** | **65** | **47** | **6** | **139** |
| Duplicate references absorbed | | | | | **73** (= 212 − 139) |

Severity shifts are explained by the max-severity rule: e.g. POS-35 (Low, demo duality) merges into FE-34 (Critical) as G-012; HH-02 (Critical, scanner) absorbs FE-22 (High) as G-019; several Medium frontend findings absorb into High/Critical backend gaps. No raw gap was dropped or downgraded silently — its ID and the highest applicable severity survive in the canonical row.

Largest merges (examples): G-001 absorbs 7 sources (POS-28, INV-01, INV-02, INV-12, HH-10, MOD-Inventory-01, MOD-Orders-01 — legs L1–L5); G-009 absorbs 4 (POS-20, HH-08, FE-29, FE-30 — offline durability/scope); G-016 absorbs 3 (POS-10, FE-06, FE-24 — customer linking); G-011 absorbs 3 (POS-22, MOD-Catalog-01, MOD-Pricing-03 — master sync); G-019 absorbs 2 Critical/High scanner findings (HH-02, FE-22). 139 canonical rows carry 212 source references; 73 references are second-or-later angles on an already-counted capability.

### 3.4 Canonical count by primary module

Primary module = the module that owns the fix (first-named owner); many rows span several modules (see register Modules column), so this table counts each canonical gap once and sums to 139.

| Primary module | Canonical gaps | Primary module | Canonical gaps |
|---|---:|---|---:|
| Frontend | 22 | Warehouse | 4 |
| POS | 17 | Customer | 4 |
| Platform (cross-cutting) | 12 | Pricing | 4 |
| Orders | 10 | Planning | 4 |
| Inventory | 8 | Integration | 4 |
| Identity | 8 | Reporting | 3 |
| Catalog | 7 | Gateway | 3 |
| Procurement | 6 | Exceptions | 3 |
| GST | 5 | Returns | 5 |
| Finance | 5 | Production | 5 |
| **Total** | | | **139** |

Reading: the frontend breadth problem (22) and POS till-system problem (17) dominate by count; by severity the Criticals concentrate in Inventory legs, POS money controls, Finance/GST posting, and delivery/handheld foundations (§4, G-001…G-021).

---

## 4. Canonical deduplicated gap register

Severity: **Critical** = money/stock truth wrong, control bypassable, or core cycle blocked · **High** = standard operation impossible or module purpose blocked · **Medium** = workaround exists, integrity/operability risk · **Low** = polish/scale. Evidence paths are as cited in the source audits (service code under `~/workspace/your_files/anaya-service-template/`, frontend under `~/workspace/your_files/anaya-complete/frontend/anaya-web/`). Failure column covers failure / reversal / reconciliation consequence.

| ID | Canonical gap | Sev | Module(s) | Sources | Evidence | Standard requirement | Failure / reversal / reconciliation |
|---|---|---|---|---|---|---|---|
| G-001 | Inventory legs L1-L5 unbuilt: POS sale/void and order confirm/cancel/dispatch do not move or reserve stock; ATP enforced only in frontend | Critical | Inventory, POS, Orders, Frontend | POS-28 INV-01 INV-02 INV-12 HH-10 MOD-Inventory-01 MOD-Orders-01 | CompleteSaleCommand.cs:90-94 emits PosSaleCompleted, no consumer; INVENTORY_INTEGRATION_PASS_SPEC.md L1-L5 spec-only; Inventory Program.cs:89-91 only 3 consumers; FE actions.ts:504-565 ATP gate | Sale posts batch-aware stock-out, void restores, confirm reserves at fulfilling store, dispatch consumes per qty, cancel releases; server-side ATP, idempotent | Stock, ATP, valuation and COGS wrong while POS reports success; oversell found at stocktake; no reversal trail |
| G-002 | Returns legs L6-L10 unbuilt: exchange/refund strand quarantined goods | Critical | Inventory, Returns | INV-03 MOD-Inventory-02 MOD-Returns-01 | Spec s7: ReturnExchanged/ReturnRefunded carry no lines, lifecycle forbids later restock/dispose; StoreId nullable | Receipt posts in plus quarantine; every outcome incl. exchange/refund carries disposition lines and releases/disposes per line; StoreId required at receipt | Returned goods permanently stranded in quarantine; stock and valuation understated; manual surgery only |
| G-003 | Supplier-return leg L11 unbuilt, no StoreId, non-cumulative cap | Critical | Procurement, Inventory | INV-04 MOD-Procurement-01 | SupplierReturn.cs has no StoreId; spec s8 per-return cap allows duplicate full-qty returns | Stock-out from GRN store on completion; cumulative cap vs accepted qty | Supplier returns overstate stock forever; duplicate returns pass |
| G-004 | Transfer legs L12/L13 unbuilt: events carry no lines, manual re-entry moves quantities | Critical | Warehouse, Inventory | INV-05 MOD-Inventory-03 MOD-Warehouse-03 | StockTransfer.cs DRAFT-IN_TRANSIT-RECEIVED; dispatch/receipt events lineless; manual TransferStockCommand is parallel path | Lines on both events, out at dispatch, in at receipt for received qty, shortfall as in-transit/exception; fence manual API | Quantities skippable, duplicable, mistypable; short receipts invisible to Inventory |
| G-005 | Actor and approver identity spoofable end-to-end; shell does not know the user | Critical | POS, Identity, Frontend | POS-25 FE-15 | OpenedBy/VoidedBy/ApprovedBy from request bodies, ApiControllerBase.CurrentUserId never called by POS; AppShell.tsx hardcodes tenant/role Owner; proxy.ts checks cookie presence only; approver is pasted GUID Till.tsx:1311 | Actor always from JWT; approver authenticated separately with permission; claims-driven shell, per-route/action gating, role landing | Void self-approval check compares two attacker GUIDs; every accountability control forgeable with pos.write; investigations conclude nothing |
| G-006 | Client-supplied price, discount and tax at till; Pricing never consumed by POS/Orders | Critical | POS, Pricing, Catalog, GST | POS-06 MOD-POS-01 MOD-Pricing-02 | AddSaleLineCommand.cs:57-58 stores UnitPrice/Discount/TaxRate from body; EffectivePriceCalculator exists but POS/Orders never call Pricing; offline cashier types price Till.tsx:508-520 | Server-side price/tax determination or signed snapshot with version; discount authority by role; customer/loyalty/stock integration contract at till | Rs0.01 prices, 100% discount, 0% tax indistinguishable from legitimate sales; day-close reconciles to wrong money |
| G-007 | Silent 0% GST fallback, no CGST/SGST/IGST split, no tax-inclusive handling; tax masters inert | Critical | POS, Catalog, GST, Frontend | POS-08 DOM-06 | lib/tax-rates.ts: unknown rate or gateway failure returns 0, first 100 HSN only; SaleLine.cs:102-104 single rate, tax-on-top; GST Events.cs header: computes nothing | Tax determination engine: HSN/slab effective-dated, place-of-supply split, inclusive back-calculation, cess, fail-closed when rate unknown | Under-collected GST is retailer liability; GSTR cannot be produced from POS lines; correction needs credit notes per bill |
| G-008 | Expected cash ignores refunds, payouts, drops; non-blind count, variance ungoverned | Critical | POS, Returns, Finance | POS-17 POS-18 MOD-POS-04 | CloseDaySessionCommand.cs:85-115 opening plus capped cash on COMPLETED sales only; CloseDay.tsx:87 pre-fills expected; no cash-movement entity | Full drawer ledger, denomination blind count, variance reason plus manager sign-off above threshold, tender-by-tender expected vs declared, settlement feed to Finance | Honest cashiers show false shortages; theft hides in unrecorded movements; variance is noise |
| G-009 | Offline queue in localStorage, POS-sale-only, no PWA shell; silent loss of paid sales | Critical | Frontend, POS | POS-20 HH-08 FE-29 FE-30 | lib/offline-queue.ts best-effort writes swallow quota errors; no manifest/service worker/IndexedDB in public/; returns/receive/count/pick have no offline path; FAILED entries clearable | Installable PWA, IndexedDB durable queue with write-confirmation before receipt, offline catalogue/price/tax snapshot, shell sync badge, aged-queue escalation | Clearing browser data loses completed paid sales; stock, cash, GST understate with no trace; customer holds unknown receipt |
| G-010 | Offline sync is status-marking, not ingestion/conflict protocol | Critical | POS, Frontend | POS-21 HH-09 MOD-POS-03 | OfflineSyncQueue/SyncConflict manual transitions, resolution is free text changing nothing; replay is FE re-creating sale via normal APIs; no master delta sync | Idempotent atomic ingestion per document with ack/reject reasons, per-till sequence, deterministic conflict effects executed by system, business-date assignment | Resolved conflict can leave sale/stock/cash inconsistent; partial replay double-posts payments; Z diverges from reality |
| G-011 | No master-data sync down server to store to device | Critical | Catalog, Pricing, Inventory, POS, Frontend | POS-22 MOD-Catalog-01 MOD-Pricing-03 | No delta/watermark/ack/heartbeat in Pos/Catalog/Pricing/FE; only seen-products cache Till.tsx:122-124; CatalogSkuUpdated and PricingPriceChanged unconsumed | Versioned delta sync of catalogue, prices, tax, promotions, customers, stock snapshot with per-device ack, effective dating, stale alarms, forced recall/block push | Tills sell stale price/tax, recalled SKUs remain sellable offline, negative-stock rule unenforceable offline |
| G-012 | Live/demo discrimination too coarse; auth or server failure presents demo figures | Critical | Frontend | POS-35 FE-34 | lib/gateway.ts any non-2xx or network error falls to demo; expired token shows demo; refresh exists lib/auth.ts:103 but no retry-on-401; all-or-nothing dashboards | Distinguish offline, 401 refresh/re-login, 403, 404-empty, 5xx; demo opt-in per session only, per-card state, demo watermark on print | Demo figures presented as shop truth; money actions possible in demo without acknowledgement |
| G-013 | Order billing and settlement absent: no tax invoice, payment, COD or settlement record | Critical | Orders, Finance | DEL-01 | Orders has no invoice entity or numbering; Order.TotalAmount is line sum; Finance consumers deferred Phase 6 | Tax invoice at dispatch/delivery with GST breakup and series, payment/COD capture, settlement reconciliation, credit release against invoice | Order can deliver and close with no bill and no money record |
| G-014 | Finance posting engine absent and no Finance screens incl. 3-way match workbench | Critical | Finance, Frontend, Procurement | MOD-Finance-01 FE-01 | Finance 0 consumers, GL structure-only pending D-4; no FE route/client, LeftNav has no Finance entry SCR-116-128 missing | Event-to-journal posting rules per tenant/store/tax; journals, failed-posting queue, supplier-invoice 3-way match, AP/AR, period close, P and L/BS screens | Received stock never becomes payable; sales never become GL; no financial truth |
| G-015 | GST ledger record-only: computes no tax, no auto-posting from documents | Critical | GST, POS, Orders, Procurement, Returns | MOD-GST-01 | GST 0 consumers; ledger records caller-stated CGST/SGST/IGST per Events.cs header | Auto-posting from POS/Orders/Procurement/Returns via tax engine, place-of-supply, HSN summary | Tax charged at till has no ledger behind it; filing and ITC unreconcilable |
| G-016 | Customer linking and loyalty not wired at till; no Customer module screens | Critical | Customer, POS, Frontend | POS-10 FE-06 FE-24 | Till.tsx:9-11 sells walk-in; customerId null hardcoded lib/pos-api.ts:331; CREDIT tender free-text reference Till.tsx:1124-1141; SCR-109-115 missing | Phone lookup/quick-create/attach, points and udhaar balance, redeem, credit-limit check, loyalty earn/redeem with reversal | Loyalty liability never accrues; credit sales unreconcilable; returns cannot verify purchaser; history unreconstructable |
| G-017 | No POD, failure handling, or delivery screens | Critical | Orders, Frontend, Warehouse | DEL-03 MOD-Orders-04 FE-02 | Delivery is courier free text plus tracking plus DeliveredAt; no recipient/signature/OTP/photo/geo, attempts, RTO leg; no orders-api or route SCR-092-101 | POD capture, failed-attempt workflow with reattempt/RTO stock leg, order/fulfilment/delivery/COD screens, logistics placeholder contract | Delivery unprovable, failures strand stock and cash, omnichannel cycle has no UX |
| G-018 | Pick/pack disconnected state machines; no warehouse screens or scan verification | Critical | Orders, Warehouse, Frontend | DEL-05 HH-05 FE-03 | Orders Fulfilment and Warehouse Pick parallel manual machines, pick lines no ordered qty, no carton record; no FE route/client SCR-055-064 | One scan-verified pick task from fulfilment, short-pick exception, pack/carton record, putaway/bin/batch-trace/dispatch/transfer screens | Shortfall unknowable in Warehouse; dispatch unmanifested; warehouse operation has no UX |
| G-019 | No scanner abstraction: camera QR and Bluetooth absent, wedge focus-dependent | Critical | Frontend | HH-02 FE-22 | Zero getUserMedia/BarcodeDetector/ZXing/Bluetooth hits; wedge types into focused till search Till.tsx:393; no scan on receive/check/returns | One scan pipeline: camera with torch/continuous, wedge prefix/suffix, BT HID/SPP, GS1 parsing, routed to active task, audible/haptic feedback | Phone/tablet without wedge cannot scan; scans land in wrong field; field flows blocked |
| G-020 | No Procurement screens: PO must be created outside UI | Critical | Frontend, Procurement | FE-04 | Only procurement-api reads SENT POs pageSize 20; SCR-030-039 missing | Supplier, requisition, RFQ comparison, PO list/form/detail/print/approval screens | Source-to-pay starts off-system; receive screen depends on invisible PO creation |
| G-021 | No Pricing/Promotions screens: nobody can set or approve a price | Critical | Frontend, Pricing | FE-05 | Only GET effective price lib/pos-api.ts:609; SCR-074-080 missing | Price lists, price-change approval/effective dating, promotions CRUD, markdown/override log | Cashier sees price only at sale; price governance impossible in UI |
| G-022 | No device/till provisioning or registration; any GUID trusted | High | Identity, POS, Frontend | POS-01 HH-01 FE-31 | Register.cs only store/code/name/opening cash/status; OpenDaySessionCommand never verifies till exists/active/store; stores/tills from config/stores.json fixed GUIDs | Device enrolment bound to tenant/store/register/role, revocable, heartbeat/version/capability, block unenrolled from opening day | Phantom or deactivated till rings sales into day-close, stock and GL; no trustworthy device trail |
| G-023 | Day session has no business date; multiple sessions per till per day; one-open race | High | POS | POS-02 | DaySession timestamps only, no business_date/timezone/cut-off; PosDbContext.cs:131-134 indexes non-unique | Business date plus trading cut-off per store, one session per till per date, DB partial-unique single OPEN | Sales split or merged across days; Z, GST day summary and variance stop matching calendar |
| G-024 | Day open/close guards incomplete: drafts, offline queue, completion after close | High | POS, Frontend | POS-03 | CloseDaySessionCommand.cs:53-82 closes regardless; CompleteSaleCommand does not re-check session OPEN | Close blocked or supervised override while drafts/held/offline/conflicts exist; completion only in open session; stale-session escalation | Completed-after-close cash has no expected line; queued sales sync into closed day changing totals after Z |
| G-025 | No shift/cashier session, drawer accountability or handover | High | POS, Frontend | POS-04 | No shift entity/UI, grep shift zero files; Sale has no cashier id | Cashier shift inside day, float, X-read, blind handover, per-cashier tender totals, PIN quick-switch | Variance unattributable with two cashiers; abuse analysis has no actor per sale |
| G-026 | Promotions exist in Pricing but never reach the till | High | Pricing, POS, Frontend | POS-07 | Promotion/DiscountRule exist; FE uses only finalPrice actions.ts:293-301; SaleLine has no promo reference | Basket promotion engine or Pricing quote, applied promo recorded per line, stacking/coupon rules | Promos do not run or are faked with manual discount; returns refund wrong amount, ROI unmeasurable |
| G-027 | No discount authority, reason codes or bill-level discount | High | POS, Identity | POS-09 | Line discount free amount clamped only; Identity ApprovalLimit never consulted by POS | Role discount limits, authenticated manager override, reason codes, bill discount prorated to lines | Sweethearting invisible; cash correct while margin bleeds |
| G-028 | No hold/recall/suspend | High | POS, Frontend | POS-11 | Sale states DRAFT/COMPLETED/VOIDED/RETURNED only; FE one active sale | Suspend with reason/recall code, held list per store, cross-till recall, expiry sweep, held value reporting | Cashier blocks till or voids/re-rings; stranded drafts complete into wrong sessions |
| G-029 | Split payment tender rules missing | High | POS | POS-12 | Overpayment any method, no tender correction, AUTHORISED counts to completion, reference optional/non-unique, first 100 payments only CompleteSaleCommand.cs:73-74 | Change only from cash, non-cash capped, tender correction, auth expiry/capture policy, mandatory unique electronic reference | UPI overpay creates unpayable change; failed capture leaves completed unpaid sale; settlement unmatchable |
| G-030 | VOUCHER and CREDIT tenders unvalidated; no gift-card/coupon/wallet; no settlement-batch reconciliation | High | POS, Customer, Finance | POS-13 | SalePayment.cs method enum is whole validation; manual gateway seam always confirms lib/payment-gateway.ts | Validate instruments against ledgers, credit account plus limit, tender reconciled to settlement source at close | Same voucher spent twice; credit with no debtor; short-settlement found days later |
| G-031 | Line-void/correction has no audit trail | High | POS | POS-14 | RemoveSaleLineCommand hard delete, no reason/approver/retained record | Line-void as recorded event with item/qty/value/reason/cashier/approver, reported on Z | Ring, take cash, delete line, pocket difference leaves zero evidence |
| G-032 | Whole-sale void: no payment reversal, no post-close policy, approver unauthenticated | High | POS | POS-15 | VoidSaleCommand flips status; payments not reversed, closed-session void not blocked, approver GUID from body | Void reverses tenders, same-session only else return/credit note, authenticated manager approval, time window | Drawer cash out unrecorded; closed-day Z no longer matches; fake void restocks goods that left |
| G-033 | Return/exchange at till not integrated with POS day, tender or sale status | High | Returns, POS, Frontend | POS-16 MOD-POS-02 | Sale never marked RETURNED, no POS consumer; exchange difference computed in FE not rung in day session; cash refund misses expected cash; lookup capped 1000 bills | Return/exchange as till transactions in open session, credit note, original-tender refund, sale status and returned-qty tracking, window/no-receipt policy | Drawer short vs expected; exchanged goods leave without sale record; repeat return not prevented |
| G-034 | No X/Z report; close summary is a screen not a fiscal record | High | POS, Reporting | POS-19 | No report entity/endpoint; PosDaySessionClosed carries only closing/expected/variance Events.cs:183-185 | X interim read; Z sequential immutable stored snapshot with sales/tax/tender/void/discount/refund breakdown, reprints marked | Figures drift after close with no frozen record; GST day summary has no source document |
| G-035 | Receipt is browser print of a screen, no fiscal/reprint control | High | POS, Frontend | POS-23 | Till.tsx:218-292 window.print CSS; no GSTIN/HSN/CGST-SGST split, duplicate marking, gift/email receipt, print queue | Structured receipt document for print/PDF/email, fiscal fields, reprint control, printer abstraction with failure handling | Noncompliant bill; duplicate receipts enable repeat returns; printer jam means no bill |
| G-036 | Permissions too coarse; no manager-override workflow or audit log | High | Identity, POS, Platform | POS-26 DOM-12 | Only pos.read/pos.write across 29 ops; PermissionCatalog 38 read/write pairs, no action or data-scope permissions | Action-level permissions, store/region data scope, step-up manager auth, immutable audit queryable by store/cashier/action | Cashier given pos.write to sell gains void/close/conflict powers, unattributably |
| G-037 | Multi-store/multi-till in shape not control | High | POS, Identity, Frontend | POS-27 | User-store assignment unused, sale store/till not checked vs session, invoice uniqueness global PosDbContext.cs:157 | Store-scoped authorisation, session-sale consistency, invoice series per store/FY, consolidated multi-till close | Sales booked to wrong store/state tax; cross-tenant invoice collisions block billing |
| G-038 | Invoice/document numbering client-generated or caller-supplied, no series/gap control | High | Platform, POS, GST | POS-29 DOM-04 | lib/invoice.ts timestamp plus 3 random digits; 7+ create commands caller-supplied numbers uniqueness-checked only | Numbering service per tenant/store/document/FY, atomic allocation, offline till blocks, gap audit, number at completion | GST audit flags missing/duplicate serials; abandoned drafts burn numbers; offline collisions reject synced sales |
| G-039 | Concurrency and silent pagination ceilings across till and frontend | High | POS, Frontend | POS-32 FE-33 | Version not a concurrency token PosDbContext.cs:114; caps: till search 20, returns/day sales 1000, stock 1000, open POs 20, HSN 100, ledger 20 | Optimistic concurrency, server search/pagination with showing X of Y, direct invoice lookup, server aggregates | Lost updates; silent undercount of day sales/returns is money-truth bug at volume |
| G-040 | No till/platform observability: sync lag, queue age, version, tracing, metrics | High | Platform, POS | POS-33 MOD-Platform-01 | Health is DB only; no OpenTelemetry/Serilog/correlation in any Program.cs | Fleet dashboard plus traces/metrics/logs, correlation gateway-service-consumer, outbox/inbox lag and DLQ dashboards, alerting | Till silently offline for days found at stocktake; incidents untraceable across 17 services |
| G-041 | Till ergonomics and handheld/tablet fitness unverified | High | Frontend, POS | POS-34 FE-23 | Desktop form layout, small targets py-1/h-7, type number inputs, no quick-keys grid, only Enter shortcut | Tablet/handheld till mode: 44px targets, quick-grid, qty stepper, tender keypad, F-key map, held bills, verify 768px and 360px | Slower queues, mouse dependence at peak, error-prone on tablet |
| G-042 | Allocation distribution teleports stock; single-SKU, no receipt confirmation | High | Inventory, Warehouse | INV-06 | CompleteAllocationCommand TRANSFER_OUT plus IN same transaction instantly sellable; no lines/pick/pack/ASN; channel earmark never completes | Multi-line distribution: allocate, pick/pack, dispatch in-transit, store receipt confirmation with variance | Destination sells stock still on truck; short/over receipt undetectable |
| G-043 | Batch quantity not tracked; no FEFO/expiry block/recall propagation; no batch creation at GRN | High | Inventory, Catalog, Frontend | INV-07 DOM-11 FE-25 | StockBalance SKU x store, ledger BatchId optional unvalidated; ReceiveFlow offers only existing ACTIVE batches, no batch creation | Batch balances per store, FEFO issue, expired/recalled unsellable and quarantined, create batch at GRN with mfg/expiry/supplier lot, recall trace to sales | Perishables receive into no/stale batch; expiry and recall unenforceable; traceability broken at first step |
| G-044 | No replenishment signal: no reorder parameters, suggestion manual and creates nothing | High | Planning, Inventory, Frontend | INV-08 MOD-Planning-02 FE-26 | No reorder/min/max/safety/lead-time anywhere; ReplenishmentSuggestion manually created, approval creates no PO/transfer; FE flags only ATP zero | Per SKU-store parameters, signal from ATP plus in-transit plus demand, approved suggestion converts to PO/transfer with linkage | Reorder triggers only at zero; stockouts structural even once sales deplete stock |
| G-045 | Cycle-count integrity holes and no scan-to-count flow | High | Inventory, Frontend | INV-09 HH-04 FE-21 | SystemQty caller-supplied AddCycleCountLineCommand, no blind/freeze/recount, posting caps 100 lines; no count screen SCR-071-073 missing | System snapshot at start, blind scan-to-count handheld flow, recount and variance approval, full-line posting, location/batch counting | Count variance can be fabricated; shrinkage hidden; stocktake unusable in field |
| G-046 | No demand/supply orchestration: warehouse work not generated, assortment drives nothing | High | Warehouse, Planning, Inventory | INV-15 MOD-Warehouse-01 | Warehouse auto-creates nothing from GRN/order, caller-supplied IDs; assortment not connected to allocation/replenishment/POS sellability | GRN to putaway and order to pick task generation, assortment-driven allocation/replenishment, distribution planning cycle | Central-to-store flow is manual re-typing; listed range and stock diverge |
| G-047 | Home delivery from store not modelled: no address/slot/serviceability/sourcing | High | Orders | DEL-02 | Order.StoreId nullable, Fulfilment.WarehouseId only; no address/contact/slot/geo | Delivery address plus slot plus serviceability, store/warehouse sourcing decided and recorded at confirm | Fulfilling node undecidable, same root as L3 StoreId blocker |
| G-048 | Partial delivery unrepresentable end-to-end | High | Orders | DEL-04 | Split fulfilments exist but order status single-valued, delivery has no lines, no qty delivered/refused/damaged | Line-level delivered/refused quantities, derived partial states, billing/charge adjustment per outcome | Partial outcomes billed and stocked as complete or not at all |
| G-049 | Dispatch documentation absent: challan, e-way, label/AWB, manifest | High | Orders, Warehouse, Integration | DEL-06 | DispatchFulfilmentCommand status only; courier free text on Delivery | Challan and e-way where applicable, carrier/AWB placeholder-configurable, dispatch manifest, vehicle/driver/route | Goods move without fiscal/logistics documents; carrier claims unprovable |
| G-050 | Courier/COD and bank/card settlement reconciliation absent | High | Orders, Finance | DEL-11 MOD-Finance-03 | No remittance, shortage/claim, courier payable; settlements record-only no line items, no statement import | COD remittance matching, courier payable/claims, statement import placeholder, auto-match with unmatched queue | Cash collected by courier unreconciled; short-settlement invisible |
| G-051 | Scan-to-receive GRN absent; receive depth thin | High | Frontend, Procurement, Warehouse | HH-03 FE-27 | ReceiveFlow.tsx manual PO pick, typed qty, batch dropdown; no ASN/invoice capture, putaway hand-off, damage evidence | Scan PO/ASN then products accumulating qty, batch/expiry capture, QC, live variance, invoice capture, putaway task generation | Receiving errors typed in; QC rejects and shortages lack evidence trail |
| G-052 | Scan price-check absent | High | Frontend, Pricing, Inventory | HH-06 | Scanning only adds to bill; check-stock is desktop table | Price-check mode: price, offer, stock here and nearby, batch/expiry | Staff cannot answer price/stock without ringing a bill |
| G-053 | Label printing absent; POS remainder screens missing | High | Frontend, POS | HH-07 FE-14 | Only receipt window.print; no shelf/batch/GRN/carton/shipping labels or printer abstraction; SCR-088/090/091 missing, shift/drop/bill-register fragments only | Label templates plus printer abstraction with reprint; price-label verify, conflict detail, store expenses/audit, bill register screens | Shelf prices unverifiable, cartons unlabelled, store ops off-system |
| G-054 | No custom attributes/EAV/JSONB extension; no domain-config UX | High | Platform, Catalog, Frontend | DOM-01 FE-17 | No attribute-definition table, skus fixed columns sql/02:78; SKU form hardcoded SkuManager.tsx, no attribute/variant/UoM-conversion UI, HSN/slabs read-only | Tenant custom attributes per entity typed/validated/searchable in API and reporting; config UX for attributes, variants, conversions, tax, barcodes, numbering, templates | Every new industry is schema plus code in 4 layers per service |
| G-055 | No configurable workflow/state-machine engine | High | Platform | DOM-02 | Every lifecycle hard-coded DDL CHECK plus const strings, blueprint s6 | Versioned state machines per document/tenant with guards/required fields, retail flows as seed | Process change per vertical or tenant requires code release |
| G-056 | No tenant config or feature flags | High | Identity, Platform | DOM-03 | tenants status only sql/01:18; grep feature flag/tenant config zero | Typed tenant settings with per-store override plus flags in server/JWT/UX, audited | One build cannot serve many verticals; behaviour differs only by deployment config |
| G-057 | Approval chains: limits written never read; single-step approvals only | High | Identity, Platform, Pricing | DOM-05 MOD-Pricing-04 | approval_limits CRUD, no consuming service reads it; price-change approval single-step | Amount-band ordered approvers, maker-checker, delegation/escalation, wire PO/refund/adjustment/price/budget/AI through it, scheduled price apply/rollback | Approval policy unenforceable; high-value documents single-approved |
| G-058 | Pricing rules engine thin: single max promotion, no conditions/stacking | High | Pricing | DOM-07 | EffectivePriceCalculator max single discount, discount_rules PERCENT/FLAT only sql/03:69 | Conditions channel/segment/qty/time/store, stacking/priority, BOGO/bundle/threshold, list precedence, explain-why-this-price | Real retail offers unrepresentable except manual discount |
| G-059 | No industry template packs or tenant provisioning seeds | High | Platform, Identity | DOM-10 MOD-Identity-04 | CreateTenant seeds 4 roles plus 38 permissions only; Identity events unconsumed, no downstream provisioning/deprovisioning | Template packs retail/grocery/apparel/pharma/manufacturing/distribution seeding masters/tax/reasons/workflows/numbering/dashboards/flags; provisioning consumers, cache/session revocation | New tenant/vertical starts empty; deactivated users retain cached access |
| G-060 | Reporting configurability and screens: KPI formulas compiled, 26 screens near-absent | High | Reporting, Frontend | DOM-15 FE-11 MOD-Reporting-01 MOD-Reporting-04 | KpiValueDerivation compiled, definitions read-only; owner dash reads K01 only, getDashboards never called; named out-of-scope KPIs K03/K10/K12/K25/K28-K30/K37/K46/K50-K52 | Tenant KPI definitions, R01-R24 reports with filters/drill/export/schedule, dashlet config per role, close named KPI input gaps | Largest R6 module is a fragment; decisions run on demo constants |
| G-061 | No platform-admin cross-tenant lifecycle | High | Identity | MOD-Identity-01 | Blueprint s7/s12 deferred; tenants reads gated only by authorization | Platform admin, provision/suspend/offboard/export, audited support impersonation | SaaS operation and support unsafe/manual |
| G-062 | Shared HMAC signing key in all services; RS256/JWKS deferred | High | Identity, Gateway, Platform | MOD-Identity-02 | Blueprint s8 production note; Gateway Program.cs comment | RS256 plus JWKS, key rotation, per-service audience, secret management | One leaked service key forges any tenant/user |
| G-063 | Pricing test parity missing | High | Pricing | MOD-Pricing-01 | No PricingApiTests/ValidatorTests, Domain 13 plus Handler 7 only | Api/validator parity, golden effective-price cases overlap/store-central/expiry | Money-critical calculator least tested |
| G-064 | Supplier invoice match to Finance payable and ITC leg unbuilt | High | Procurement, Finance, GST | MOD-Procurement-02 | ProcurementInvoiceMatched/Approved unconsumed per Finance header | Payable creation plus ITC trigger on match/approve, duplicate-invoice guard | Matched invoices never become payable or credit |
| G-065 | Subcontracting record-only | High | Production, Inventory, GST | MOD-Production-01 | subcontractors/subcontract_orders sql/05:213-252 TO CONFIRM 17.8; send/receive/close only | Material issue, job-work challan/GST, receipt scrap/by-product, costing, stock legs | Job-work stock and tax untracked |
| G-066 | Production to Planning actuals/MRP consumer deferred | High | Production, Planning | MOD-Production-02 | ProductionWorkOrder events unconsumed per Events.cs header | Planning actuals consumer, MRP explosion from BOM plus demand | Production invisible to planning; materials short |
| G-067 | Valuation has no home: weighted-average, COGS, snapshots missing | High | Inventory, Finance, Reporting | MOD-Inventory-04 | Ledger quantities-only; Gate G1 weighted average unimplemented; Reporting K12/K52 blocked | Valuation module per SKU/store, COGS feed to Finance, snapshots for Reporting | Inventory value, COGS and margin unprovable |
| G-068 | No Production screens | High | Frontend, Production | FE-07 | No route/client SCR-042-054 | BOM, work orders, capacity, issue, confirmation, QC, scrap, subcontracting, costing screens | MAKE SKUs creatable but never manufacturable in UI |
| G-069 | GST screens and filing generation absent | High | Frontend, GST | FE-08 MOD-GST-02 | Slabs/HSN read-only in Catalog hub; gst_filings record-only FileGstFilingCommand | GSTR-1/3B generation/validation/JSON export, ARN tracking, e-invoice/e-way placeholder flow, ITC and recon workbenches SCR-129-136 | Tax charged with no filing surface; returns prepared off-system |
| G-070 | ITC reconciliation record-only, no GSTR-2B matching | High | GST, Exceptions | MOD-GST-03 | ITC CLAIMED/REVERSED only, no line items or matching rule | 2B import, line matching, eligibility/reversal rules, mismatch to Exceptions | Input credit claimed unreconciled; reversal exposure |
| G-071 | No Planning screens | High | Frontend, Planning | FE-09 | No route/client SCR-021-029 | Forecast, assortment, OTB, markdown, replenishment queue approve-to-PO/transfer, learn/replan screens | Reorder is human noticing ATP zero |
| G-072 | Forecasting model absent: quantities caller-stated | High | Planning, POS, Orders | MOD-Planning-01 | No consumers, RecordActualQtyCommand manual, WAPE/Bias recorded not computed | Actuals consumer with netting rule, forecast methods as config, computed accuracy | Forecast is typed opinion; replenishment signal baseless |
| G-073 | Exceptions/AI: no detection, approval applies nothing, no approval inbox | High | Exceptions, Frontend | FE-10 MOD-Exceptions-01 MOD-Exceptions-02 | Anomalies via API caller string, MarkExecuted recorded externally, approvals nav placeholder demo badge; SCR-175-182 missing | Detection registry/consumers deterministic first, approved-recommendation executors with human gate and rollback, anomaly/AI/recall screens, single approvals inbox | Governed-approval promise is paperwork; anomalies undetected |
| G-074 | Webhook dispatcher log-only, never called; no integration admin UI | High | Integration, Frontend | MOD-Integration-01 FE-19 | LogOnlyWebhookDispatcher, no handler calls it, no worker; no FE route SCR-163-174 | Dispatcher worker signed HMAC retry/DLQ/receipts config-gated, integration dashboard/config/failure queue/audit/health UI | External systems never notified; placeholder vendors not configurable in UI |
| G-075 | No typed adapter contracts for 7 external points | High | Integration | MOD-Integration-02 | Registered systems plus config secret references sql/16:45 only | Typed interfaces payment/marketplace/logistics/e-invoice-e-way/bank/SSO/import-export with fake contract tests | Vendor freeze later becomes rewrite; placeholder rule gives no seam proof |
| G-076 | Channel/B2B order ingestion and credit/receivable feed absent | High | Orders, Finance, Integration | MOD-Orders-02 | Channels masters exist, no marketplace/OMS connector; credit check record no Finance limit feed | Channel ingestion contract, Finance-owned credit limit, receivable on dispatch/invoice, payment capture | Omnichannel orders and B2B credit off-system |
| G-077 | Refund cap vs caller-declared ReturnedValue; return lines carry no price | High | Returns, Finance, GST | MOD-Returns-02 | RETURNS_EXIT_CHECK s6 decision open; cap CreateRefundCommand.cs:79-90 | Store ReturnedValue on return or price snapshot from source, cap and tax reversal computed not declared | Refund can exceed value returned by declaration; Finance/GST legs depend on it |
| G-078 | Customer identity key deferred; no dedupe/merge/consent/privacy | High | Customer | MOD-Customer-01 | Identified by phone until Phase 5 sql/11:40, plain indexes no uniqueness/merge | Freeze identity key, dedupe/merge, consent/preferences, export/erase | Duplicate customers fragment loyalty, credit and history |
| G-079 | Loyalty earn rule and consumer absent; expiry unscheduled | High | Customer, POS, Finance | MOD-Customer-02 | No PosSaleCompleted consumer, earn unspecified, ExpirePointsCommand caller unknown | Configurable earn/redeem, POS integration, expiry job, liability feed to Finance | Points only via API; liability unrecorded |
| G-080 | Accounting periods/close/lock absent in Finance | High | Finance | MOD-Finance-02 | fiscal_year free text on budgets only | Period calendar, open/close/lock, year-end, back-dating control | Closed periods mutable; audit failure |
| G-081 | Inventory screens beyond check-stock missing | High | Frontend, Inventory | FE-12 | app/app/stock/check balances/ATP/20-row ledger only; SCR-065-073 remainder missing | Ledger detail/valuation, reservations, allocation workbench, reorder config, adjustment approval screens | Holds reducing ATP invisible and unmanageable |
| G-082 | Returns work-queue screens missing beyond one flow | High | Frontend, Returns | FE-13 | Single app/app/pos/return flow; SCR-102/105/106/108 missing | Return list/search, inspection queue, disposal/supplier-return approval, credit-note register | Return started yesterday cannot be found or resumed |
| G-083 | Admin/org masters screens are nav placeholders | High | Frontend, Identity | FE-16 | LeftNav Shops/Team/Tills/Settings placeholders, COMPANY switcher hash; SCR-001-008 missing | Company/store/warehouse CRUD, roles/permissions matrix, approval matrix, reason codes, team/user admin | Organisation cannot be administered in UI |
| G-084 | Onboarding saves nothing; verification accepts any code | High | Frontend, Identity | FE-18 | verify any 6-digit demo, business-details/set-up-shop/invite-team unsaved | Real verification, persisted setup wired to Identity, invites with roles, resumable checklist | New tenant cannot be provisioned through UI |
| G-085 | Accessibility below WCAG AA | High | Frontend | FE-38 | 69 aria usages, focus outline-none, no focus-visible/skip link, text-faint contrast risk, tables horizontal scroll | WCAG 2.2 AA: focus ring, skip link, form errors, live regions, contrast, keyboard-only sell/return/receive, reduced motion/zoom | Keyboard/screen-reader users cannot complete till flows |
| G-086 | Test/CI proof absent: 17 exit checks unrun, no E2E/component/a11y tests | High | Platform, Frontend | FE-42 MOD-Platform-02 | 144 FE tests lib only; DB tests skip without env RequiresPostgresAttribute; live proof Identity-only | CI ephemeral Postgres/Mongo/RabbitMQ full suite, consumer contract tests, Playwright day loop live/demo/offline, a11y CI, clear exit-check queue | Every PRESENT is code-evidence not run-evidence; regressions ship |
| G-087 | Barcode/scan lookup capped client-side; barcode model thin | Medium | Catalog, Frontend, POS | POS-05 INV-14 HH-11 | actions.ts:192-198 first 100 SKUs matched client-side; stock check capped 1000 balances; one nullable barcode per SKU, no pack/UoM/weight/GS1 variants | Indexed barcode lookup endpoint unique per tenant, multiple barcodes incl. pack/UoM, embedded weight/price parsing, PLU | Unscannable items rung as similar SKU or manual price; stock and margin wrong silently |
| G-088 | Peripherals: keyboard-wedge only, no drawer/scale/display/terminal hooks | Medium | Frontend, POS | POS-24 FE-28 | No drawer kick, scale, customer display, terminal status; receipt window.print only | Per-register peripheral profile, drawer only on recorded events, captured scale weight, thermal templates, diagnostics | Drawer opened by key unrecorded; typed weights shrink; customer cannot verify total |
| G-089 | Weighed/loose, UoM, pack and serialised goods thin; conversions never applied | Medium | Catalog, POS, Inventory | POS-30 DOM-09 | SaleLine qty decimal no UoM; sku_uom_conversions exists, no transaction applies it; base_uom_id NOT NULL while RQ-08 open | Stock/purchase/sale UoM policy, conversion at GRN/POS/order/production, serial/IMEI capture, fractional rules | Stock decremented in wrong unit once L1 lands; serialised returns/warranty unverifiable |
| G-090 | No training mode, no-sale or paid-in/out till functions | Medium | POS, Frontend | POS-31 | No training flag, no-sale event; paid-in/out covered in drawer ledger gap | Training excluded from totals/stock; no-sale recorded with reason and permission | Training pollutes live data or never happens; drawer opens unrecorded |
| G-091 | Stock adjustment control: approver caller-supplied, no SoD or thresholds | Medium | Inventory | INV-10 | StockAdjustment ApprovedBy caller-supplied, no creator-not-approver check, single-SKU no batch/location | SoD from JWT, threshold tiers, batch/location-aware adjustments | Self-approved adjustments write off stock invisibly |
| G-092 | Reservation expiry manual only; allocation/ATP policy not configurable | Medium | Inventory | INV-11 MOD-Inventory-05 | ExpireReservationsCommand behind API ReservationsController.cs:83, no worker; whole-qty only | Scheduled expiry sweep, partial consume/release, channel TTLs, allocation policy config | Stale reservations block ATP indefinitely; channel priority unenforceable |
| G-093 | Location-level stock fictional; no bin hierarchy/capacity/pick strategy | Medium | Warehouse, Inventory | INV-13 MOD-Warehouse-02 | Putaway/pick assert LocationId plus qty, no location balance; storage_locations flat, no LPN/wave | Location balances reconciled to store balance, hierarchy/capacity, pick strategies, short-pick exception workflow | Pickers sent to empty bins; short picks recorded with no exception or count trigger |
| G-094 | Returns pickup / reverse logistics absent | Medium | Returns, Orders | DEL-07 | Return starts at in-store RECEIVED; no pickup request/address/slot/courier | Pickup scheduling and courier assignment, receipt against pickup, exchange deliver-and-collect visit | Home returns/exchanges inoperable |
| G-095 | Order allocation asserts full qty with no ATP, split, backorder or substitution | Medium | Orders, Inventory | DEL-08 | OrderLine.AllocateAll regardless of ATP; cancel blocked once picking starts | ATP-based allocation with split/backorder, substitution rules, promise date, cancel-after-pick workflow | Promises made against nonexistent stock; cancellations forced through Returns |
| G-096 | Delivery charges absent | Medium | Orders, Pricing | DEL-09 | No charge field/rule/threshold/COD fee/refund anywhere | Charge rules at capture, on invoice, pro-rata refund on partial/return | Delivery cost unrecovered or charged ad hoc off-system |
| G-097 | Handheld task UX absent | Medium | Frontend | HH-12 | No task queue, continuous scan, beep/vibrate/torch, glove targets, operator PIN switching | Task inbox per device/operator, scan feedback, shared-device switching with audit | Shared devices unattributable; field work slow and error-prone |
| G-098 | Variant matrix structure-only | Medium | Catalog | DOM-08 | variant_groups/sku_variants sql/02:124-159, comment no variant SKUs in pilot; no generated child SKUs | Attribute axes size x colour, generated child SKUs own barcode/price/stock, parent inheritance | Apparel/footwear blocker |
| G-099 | Fiscal calendar, currency, locale, timezone absent; period free text | Medium | Platform, Finance, GST, Planning | DOM-13 MOD-Planning-04 | budgets.fiscal_year free text sql/12:209, planning period sql/14:28; no currency/locale columns | Tenant fiscal year, period open/close/lock, currency/rounding, store timezone, language; one shared calendar | Finance/GST/Planning periods diverge; back-dating uncontrolled |
| G-100 | Extensible code lists hard-coded as CHECK enums | Medium | Platform | DOM-14 | CHECK-constrained enums everywhere blueprint s6 | Reference-data service for data-like code lists with tenant additions | New reason/status/type needs migration plus release |
| G-101 | Gateway: no rate limiting, caching, transformation, aggregation | Medium | Gateway | MOD-Gateway-01 | GATEWAY_ROUTES.md known limits, one destination per cluster | Per-tenant rate-limit/quota, request-id/access log, CORS, compression, multi-replica, aggregated OpenAPI | Abuse and noisy-neighbour uncontrolled; API undiscoverable |
| G-102 | Gateway auth-only, no permission pre-check or downstream readiness | Medium | Gateway | MOD-Gateway-02 | Program.cs authenticated only, health/ready checks nothing downstream | Per-route permission pre-check, readiness aggregation, circuit-breaker/timeout/retry, tenant routing headers | Dead services look healthy; every service re-checks everything |
| G-103 | Identity lifecycle thin: no invite flow, MFA, session/device policy | Medium | Identity | MOD-Identity-03 | OAuthLoginCommand JIT-link by email; INVITED status no invite command; provider choice open | Freeze IdP, invite flow, MFA policy, session revocation, login audit to Exceptions | Onboarding and account security manual; compromised sessions irrevocable |
| G-104 | Catalog SKU completeness: barcodes, media, kit/bundle, lifecycle, search feed | Medium | Catalog | MOD-Catalog-02 | skus lacks multiplicity/media/kit/substitute/lifecycle evidence | Multiple barcodes, media refs, kit composition, lifecycle status, search index feed | Range cannot be merchandised or found at scale |
| G-105 | Tax slab/HSN masters create-only, no effective-dated update | Medium | Catalog, GST | MOD-Catalog-03 | CreateTaxSlabCommand/CreateHsnMasterCommand only | Effective-dated update/end-date with audit and impact preview | Rate changes require new rows with unclear precedence; history breaks |
| G-106 | Supplier terms masters thin: contact JSON, no price lists/lead time/MOQ | Medium | Procurement, Planning | MOD-Procurement-03 | Supplier.ContactJson blob; no terms evidence | Supplier terms feeding Planning lead time and PO price suggestion, portal/EDI placeholder | Planning and PO pricing have no supplier inputs |
| G-107 | 3-way match tolerance policy not configurable | Medium | Procurement, Exceptions | MOD-Procurement-04 | ThreeWayMatches exists, tolerance config not evidenced | Configurable price/qty/tax tolerances, auto-match, exception routing | Match either blocks everything or waves through variance |
| G-108 | No routing, capacity scheduling or WIP per operation | Medium | Production | MOD-Production-03 | WorkCentre.CalendarJson unparsed; BOM versioning only | Routing, capacity/load, scheduling, WIP tracking | Work orders unschedulable; bottlenecks invisible |
| G-109 | Production costing record-only, no variance | Medium | Production, Finance, Reporting | MOD-Production-04 | ProductionCost record/update only | Standard vs actual material/labour/overhead roll-up to valuation and margin K06 | Manufactured cost and margin unknown |
| G-110 | Consumer failure: nack-requeue forever, no DLQ/retry cap/poison handling | Medium | Inventory, Platform | MOD-Inventory-06 | ProcurementGoodsReceivedConsumerWorker.cs:140,150 BasicNack requeue true | DLQ, retry budget, poison quarantine, replay tooling all workers | One bad message loops forever blocking a leg silently |
| G-111 | GST registration masters absent | Medium | GST | MOD-GST-04 | No GSTIN validation, per-state registration, scheme evidence | Registration per organisation/state driving tax engine | Place-of-supply and scheme rules have no master |
| G-112 | OTB unenforced, assortment not fed to allocation | Medium | Planning, Inventory, Warehouse | MOD-Planning-03 | OTB no cap enforced per Events.cs; assortments list/delist only | OTB vs PO commitments, assortment-to-store allocation feed | Buying exceeds budget; listed range not stocked |
| G-113 | Platform audit pipeline absent; no audit/history UX | Medium | Exceptions, Frontend, Platform | MOD-Exceptions-03 FE-37 | Audit append-only in Exceptions, other services do not emit; no audit screens SCR-014/020/171/172 | Every service publishes who/what/before/after, retention/tamper policy, timelines on masters/prices/stock/bills/approvals | Changes unattributable; CA/owner review impossible |
| G-114 | Exception cases: no SLA/escalation/auto-close | Medium | Exceptions | MOD-Exceptions-04 | Assign/investigate/resolve/close plus notes only | SLA timers, escalation, duplicate correlation | Cases age silently |
| G-115 | Reporting RECORDED values null, snapshot staleness unscheduled | Medium | Reporting, Finance, Inventory | MOD-Reporting-02 | K06 margin needs COGS, K07/K39 GL costs; CURRENT/STALE exists no scheduler | Component completeness, backfill/recompute, stale alerting | Dashlets show null/stale as current |
| G-116 | Reporting consumer exactly-once and rebuild unproven | Medium | Reporting | MOD-Reporting-03 | No idempotency keys spec s5, Mongo consistency best-effort | Redelivery/concurrency proof, rebuild-from-scratch per tenant | KPIs double-count or cannot be rebuilt after incident |
| G-117 | Import/export record-only, no parsing/mapping/validation; no UI | Medium | Integration, Frontend | MOD-Integration-03 FE-35 | Start/Complete/FailImportJobCommand only; no import/export UI | Upload, mapping templates, validation report, dry-run, partial-commit, export on lists/reports, document centre | Master data onboarding manual; documents unshareable |
| G-118 | Domain events do not fan out to webhooks | Medium | Integration | MOD-Integration-04 | Integration 0 consumers | Event-to-webhook subscription routing tenant-scoped, payload versioning | Integrations poll or miss changes |
| G-119 | OrderCancelled payload lacks prior status; no partial cancel/amend | Medium | Orders, Inventory | MOD-Orders-03 | Spec s5 draft vs confirmed indistinguishable | was-confirmed payload fix, partial cancel/amend flow | Cancel leg cannot know whether to release reservation |
| G-120 | No Finance/GST/loyalty reversal consumers on refund | Medium | Returns, Finance, GST, Customer | MOD-Returns-03 | ReturnRefunded unconsumed | Refund settlement, GST credit-note, points clawback consumers | Money, tax and points not reversed with goods |
| G-121 | Return window/policy not configurable | Medium | Returns | MOD-Returns-04 | Days/condition/restocking fee not evidenced as config | Tenant return policy enforced at create/inspection | Policy applied inconsistently by operator |
| G-122 | No campaigns/segments/coupons | Medium | Customer, Reporting, Pricing | MOD-Customer-03 | Tiers CRUD only; K28/K29/K46 blocked | Campaign linkage, segmentation, coupon issuance/redemption | Loyalty cannot drive repeat purchase measurably |
| G-123 | AP/AR ageing, dunning, payment run, TDS absent | Medium | Finance | MOD-Finance-04 | Payables/receivables plus overdue marking only | Ageing, payment proposal/run with approval, statements, TDS | Payables/receivables unmanageable at volume |
| G-124 | Budgets unenforced planning figure only | Medium | Finance, Procurement | MOD-Finance-05 | Events.cs budgets no enforcement | Warn/block checks on PO/expense, variance feed | Spend exceeds budget silently |
| G-125 | Global search searches nowhere; nav mostly placeholders; static health | Medium | Frontend | FE-20 | TopBar search nowhere, 10 of 17 nav hash/Soon, All systems normal static | Cross-entity search, permission/module-generated nav, real health/sync status, breadcrumbs/recent | Deep ERP navigation and findability fail |
| G-126 | Offline price/stock truth not surfaced to cashier | Medium | Frontend, POS, Inventory | FE-32 | ATP skipped offline, cached price stale no age shown | Price-cache age, offline stock snapshot with oversell warning, stale-cache override policy surfaced pre-completion | Cashier completes sale unaware price/stock may conflict on sync |
| G-127 | Error/loading/empty states absent | Medium | Frontend | FE-36 | No error.tsx/loading.tsx/not-found.tsx in app/ | Route error boundaries with retry/reference, skeletons, empty states, 403/404 in shell | Gateway 500 renders as demo or crash, never honest error |
| G-128 | Responsive depth is stacking only; no tablet layouts or theme toggle | Medium | Frontend | FE-39 | Breakpoints mostly grid stacking, max-w 1180 wastes wide screens, light tokens unswitched | Per-flow tablet till/count/pick and phone approval layouts, full-width grids, density/column chooser, persisted theme | Field and desktop both compromised |
| G-129 | No i18n/locale framework | Medium | Frontend | FE-40 | Hardcoded English, INR/date formatting ad hoc per module | Locale framework en plus Hindi/regional, one Indian formatter, config labels | Shop-floor staff primary users underserved |
| G-130 | Component system too thin for 160 missing screens | Medium | Frontend | FE-41 | 5 UI primitives, modules hand-roll divergent tables/forms/buttons | Shared grid/form/modal/stepper/queue/approval components on tokens with catalogue | New screens diverge and slow every module |
| G-131 | Idempotency absent outside 8 document services | Medium | Platform, Catalog, Customer | MOD-Catalog-04 MOD-Customer-04 MOD-Platform-03 | No keys Catalog/Pricing/Customer/Finance-payments/GST/Planning/Exceptions/Integration creates | Uniform idempotency-key policy all mutating endpoints plus consumer inbox everywhere | Retries double-create masters, points and payments |
| G-132 | Event contracts unversioned; 103 of 124 events unconsumed unclassified | Medium | Platform | MOD-Platform-04 | Events.cs 653 lines unversioned records; payload fixes already needed L4/L9/L11/L12 | Schema versioning/compatibility, catalogue with owner/consumer registry, classify informational vs missing leg | Payload change breaks consumers silently; missing legs hide among informational events |
| G-133 | Scheduled reconciliation jobs absent across cycles | Medium | Platform, Finance, GST, Inventory | MOD-Platform-05 | Only GST/Finance record-only recon; no stock-ledger, sales-cash-GL, points-liability proofs | Scheduled recon per cycle creating Exceptions cases on break | Blueprint non-negotiable unimplemented; breaks found at audit |
| G-134 | No customer tracking, ETA or delivery notifications | Low | Orders, Frontend | DEL-10 | No tracking page, notification or ETA artefact; no orders screens | Tracking view, SMS/WhatsApp/email hooks, ETA from dispatch | Customers chase store manually; failed deliveries surprise both sides |
| G-135 | HSN master global uniqueness vs tenant-scoped slabs inconsistent | Low | Catalog, GST | DOM-16 | hsn_masters UNIQUE(hsn_code) global sql/02:189 | Consistent global-vs-tenant ownership, tenant override with effective dating | Tenants collide on reference data |
| G-136 | Gateway authenticated forwarding not proven live | Low | Gateway | MOD-Gateway-03 | GATEWAY_ROUTES.md NOT proven | Live contract test all 17 prefixes incl. anonymous ordering | Routing/auth regressions found by users |
| G-137 | Identity test coverage thinnest after Pricing | Low | Identity | MOD-Identity-05 | 49 tests, Api tests 2 | Api/validator parity, cross-tenant isolation tests across services | Tenant-isolation regressions undetected |
| G-138 | Shell polish: bell/avatar/environment static | Low | Frontend | FE-43 | Bell count no panel, avatar no menu/logout, PRODUCTION label static, starter assets | Notification/approval drawer, user menu, environment from config, remove starter assets | Users cannot logout or act on notifications in shell |
| G-139 | Frontend performance/caching unaddressed | Low | Frontend | FE-44 | Dashboards fan out gateway calls, no lookup caching | Lookup caching with invalidation, dedupe, bundle budget, asset policy | Slow dashboards as modules land |

---

## 5. Module scorecard — 17 services + Gateway + Frontend

Maturity % is an **auditor judgement**, not a measured metric: it weighs (a) whether the module's core transaction chain closes end-to-end, (b) consumer/event legs built vs emitted, (c) frontend screens vs R6, (d) test evidence. 100% would mean operable in a real store/warehouse with reconciliation and live proof; nothing is near that because live proof is Identity-only and 17 exit checks are queued unrun (G-086). Consumers/tests from audit 03 §3; screens from audit 04 §2.

| # | Module | Maturity | Evidence snapshot | Top canonical gaps |
|---|---|---:|---|---|
| 5000 | Gateway | 55% | YARP auth proxy, 16 tests, forwarding not proven live | G-101, G-102, G-136 |
| 5001 | Identity | 60% | 10 controllers, 49 tests, 0 consumers; roles/permissions/JWT present | G-005, G-036, G-056, G-061, G-062 |
| 5002 | Catalog | 65% | 7 controllers, 164 tests; masters present but inert downstream | G-011, G-054, G-087, G-089, G-098 |
| 5003 | Pricing | 45% | 5 controllers, 1 consumer, 20 tests, thinnest service | G-006, G-021, G-026, G-058, G-063 |
| 5004 | Procurement | 65% | 6 controllers, 276 tests, idempotent; PO/GRN/3-way shape strong | G-003, G-020, G-051, G-064 |
| 5005 | Production | 60% | 11 controllers, 181 tests; BOM/work-order shape, subcontracting record-only | G-065, G-066, G-068, G-108, G-109 |
| 5006 | Inventory | 55% | 9 controllers, 3 consumers, 169 tests; kernel sound, legs unbuilt | G-001, G-002, G-042…G-045, G-067 |
| 5007 | Warehouse | 50% | 5 controllers, 163 tests; documents exist, work not generated | G-004, G-018, G-046, G-093 |
| 5008 | POS | 55% | 6 controllers, 191 tests; online sale core good, till system absent | G-001, G-005…G-011, G-022…G-038 |
| 5009 | Orders | 50% | 6 controllers, 263 tests; spine modelled, delivery/billing absent | G-001, G-013, G-017, G-047…G-050 |
| 5010 | Returns | 60% | 4 controllers, 183 tests; inspection/outcome structured | G-002, G-033, G-077, G-082, G-094 |
| 5011 | Customer | 50% | 4 controllers, 155 tests; loyalty shape, identity key deferred | G-016, G-078, G-079, G-122 |
| 5012 | Finance | 35% | 8 controllers, 288 tests, 0 consumers; GL structure-only | G-014, G-050, G-080, G-123, G-124 |
| 5013 | GST | 35% | 6 controllers, 173 tests, 0 consumers; record-only | G-007, G-015, G-069, G-070, G-111 |
| 5014 | Planning | 35% | 6 controllers, 187 tests, 0 consumers; no engine | G-044, G-071, G-072, G-112 |
| 5015 | Exceptions | 35% | 6 controllers, 169 tests; no detection, approval applies nothing | G-073, G-113, G-114 |
| 5016 | Reporting | 55% | 6 controllers, 18 consumers, 124 tests; strongest consumer estate | G-060, G-115, G-116 |
| 5017 | Integration | 35% | 6 controllers, 191 tests, 0 consumers; dispatcher log-only | G-074, G-075, G-117, G-118 |
| — | Frontend (anaya-web) | 30% | 14 app screens; 7 covered + 15 partial of 182 R6 (≈8% weighted); 144 lib tests | G-005, G-009, G-012, G-016…G-021, G-081…G-085 |

Pattern: **document/state-machine services score 50–65%** (shape, guards, tests) while **engine/posting services score ~35%** (Finance, GST, Planning, Exceptions, Integration — record-only by design or deferral). No module exceeds 65% because no module's chain closes into stock + money + reconciliation + screens + live proof simultaneously.

---

## 6. Domain-agnostic assessment

**Verdict: retail-shaped, not domain-agnostic.** Configurability today is master-data rows — categories, brands, UoMs, HSN/tax slabs, price lists, roles/permissions, approval limits, reason codes (Inventory only) — each requiring its own tables and code. The platform layer that would let one build serve grocery, apparel, pharma, manufacturing and distribution does not exist:

| Capability | Status | Canonical gap |
|---|---|---|
| Custom attributes / EAV / JSONB extension | MISSING — `skus` fixed columns, JSONB only for 4 fixed blobs + outbox | G-054 |
| Configurable workflows / state machines | MISSING — every lifecycle is DDL CHECK + domain constants | G-055 |
| Tenant config / feature flags | MISSING — behaviour differs only by deployment config | G-056 |
| Numbering service (series/FY/store/offline blocks) | MISSING — numbers caller-supplied in 7+ commands | G-038 |
| Approval chains consuming approval limits | PARTIAL — limits written, never read; single-step approvals | G-057 |
| Tax determination engine | PARTIAL — slabs/HSN inert data, POS accepts caller tax rate | G-007 |
| Pricing rules engine | PARTIAL — single max promotion, no conditions/stacking | G-058 |
| Variant matrix | PARTIAL — structure only, no generated variant SKUs (apparel blocker) | G-098 |
| UoM conversions applied in transactions | PARTIAL — conversion table exists, nothing applies it (grocery/distribution blocker) | G-089 |
| Industry templates / tenant provisioning | MISSING — tenant creation seeds roles/permissions only | G-059 |
| Industry stock policies (batch/serial/FEFO/recall) | PARTIAL — expiry date exists, no FEFO/serial/licence enforcement (pharma/grocery blocker) | G-043 |
| Action/data-scope permissions | PARTIAL — 38 coarse read/write codes | G-036 |
| Fiscal calendar / currency / locale | MISSING — period and fiscal year are free text | G-099 |
| Extensible code lists | MISSING — CHECK enums everywhere | G-100 |
| Tenant KPI/report definitions | PARTIAL — formulas compiled-in | G-060 |

Retail assumptions are baked in (`store_type HQ/STORE/WAREHOUSE`, POS day-session, loyalty tiers). The build order matters (audit 03 §5): tenant config/flags (G-056) → numbering (G-038) → approval chains (G-057) → custom attributes (G-054) → workflows (G-055) → industry templates (G-059), because templates seed the other five. Until at least G-056/G-038/G-054 exist, each new vertical is schema + code across four layers per affected service, and each new tenant process variant is a release.

---

## 7. Decisions adopted under Babi's 2026-12-19 "keep implementing" direction

The following §4/§5/§7/§8 open decisions from `INVENTORY_INTEGRATION_PASS_SPEC.md` (and the Returns refund-cap decision) are **adopted as the implementation basis** so building can proceed without re-asking. Each is **reversible**: it is a design decision recorded here, not yet code or DDL; reversing any one before its leg is built costs a spec edit, and reversing after build costs a payload/DDL migration — flag any reversal explicitly rather than silently diverging. None of these decisions was implemented by this synthesis (no code changed).

| # | Decision adopted | Settles | Reversible? |
|---|---|---|---|
| D1 | **Inventory §4(a): Orders `StoreId` required at confirm** — fulfilling store decided and recorded at order confirmation; reservation (L3) posts against that store | G-001, G-047 (DEL-02 sourcing root) | Yes — payload/validation change until L3 ships; after that, sourcing-model migration |
| D2 | **L1/L2 direct post-out/in** — POS sale completion posts stock-out directly (no POS reservation), void posts stock back | G-001 | Yes — adding POS reservation later is additive |
| D3 | **L5 partial consume** — dispatch consumes reservation per dispatched quantity, supporting split fulfilments | G-001, G-048 | Yes — whole-consume would break split fulfilment; reversal not recommended |
| D4 | **L4 `OrderCancelled` carries was-confirmed** — payload states prior status so draft-cancel (no release) is distinguishable from confirmed-cancel (release) | G-001, G-119 | Yes — additive payload field |
| D5 | **Returns `StoreId` required at receipt** — non-nullable store on return receipt; quarantine posts at that store | G-002 | Yes — validation/DDL tightening; existing null rows would need backfill if any exist |
| D6 | **L9/L10 lines + fully-accounted guard** — `ReturnExchanged`/`ReturnRefunded` carry disposition lines; return cannot close until every received line is restocked/disposed/accounted | G-002 | Yes — payload + lifecycle guard; reversal re-strands quarantine |
| D7 | **L11 StoreId from GRN + cumulative cap** — supplier return copies store from source GRN; cumulative returned qty capped against accepted qty | G-003 | Yes — entity/event field + cap logic |
| D8 | **L12/L13 lines on transfer events, out at dispatch / in at receipt** — dispatch event carries lines (stock-out, in-transit), receipt event carries received lines (stock-in), shortfall stays in-transit/exception | G-004 | Yes — payload change; manual `TransferStock` fencing follows |
| D9 | **Refund cap: store `ReturnedValue` on the return (DDL)** — adopted recommendation: persist returned value on the return document (instead of caller-declared per refund or cross-service read of source sale), cap cumulative non-FAILED refunds against it | G-077 | Yes — DDL addition; alternative (price snapshot per line) remains available if line-level tax reversal is later required |

Still **not** decided by this direction (remain owner's calls, not assumed here): customer identity key (G-078), built-in GL vs external accounting / Finance freeze (G-014), e-commerce build-vs-buy, external vendor freezes (G-075), AI-layer timing (G-073 — Python layer later per 2026-12-04 decision).

---

## 8. Verification and audit limits

- Register row count, severity counts and source-ID coverage were verified by grep/programmatic check at assembly time (commands and outputs reported to the parent agent with this synthesis): canonical rows = lines matching `^| G-`, severity tallies from the Sev column, and the Sources column containing each of the 212 raw IDs exactly once.
- All four source audits were read-only code/spec audits; nothing was run live. "PRESENT" means code-evidenced, not run-proven. Live proof remains Identity-only on the owner's machine; 17 exit checks queued (G-086).
- Maturity percentages (§5) are judgement, labelled as such; gap counts, severities and evidence paths are taken from the source audits without re-auditing code in this synthesis.
- No code was changed and nothing was pushed in producing this document.
