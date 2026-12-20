# Anaya ERP — Backlog + Smart Implementation Plan

**Date:** 2026-12-19 · **Status:** plan only, no code changed by this document · **Sources:** four gap-audit parts in `anaya-gap-parts/` (01 POS lifecycle 35 gaps, 02 inventory/delivery/handheld 38, 03 domain/modules 95, 04 frontend 44 — **212 raw gaps**) and `INVENTORY_INTEGRATION_PASS_SPEC.md` (legs L1–L13).

**Shape:** **16 epics (E1–E16), 188 stories** (S 4 · M 70 · L 84 · XL 30), sequenced in dependency-first slices (§5). Every one of the 212 raw gap IDs maps to ≥1 story; the generated coverage appendix (§8) lists gap → story for all 212, and §8.1 states the verification method honestly.

## 1. How to read this backlog

- **Story ID:** `S-E<epic>.<n>` (e.g. `S-E1.3`). Dependencies cite story IDs; `pattern` means copy the proven consumer pattern (inbox idempotency + handler/worker + tenant override) from the GRN/production consumers, per the integration spec §3.
- **Size** is relative effort for one implementer + review, not a date commitment: **S** ≤2 days, **M** ~1 week, **L** 2–3 weeks, **XL** >3 weeks — split XL stories before starting them; they are kept whole here only where the gap itself is one capability (e.g. a whole frontend module).
- **DoD** in each story row is the story-specific definition-of-done **on top of** the standard 100% module DoD checklist in §4. A story is not done on code alone.
- **Exit check** is the observable proof (scenario that must pass in tests in code and, where a service exit check exists, be added to it). Exit checks still have to run on Babi's machine — see risks (§7).
- **Order matters more than epic order.** Epics are ownership buckets; §5 slices are the build order. Frontend (E11) and platform hardening (E12) ride along with each slice instead of waiting at the end — §5.2/§5.3 say which parts when.
- **Invariants held throughout** (Gate G1 + standing decisions): negative stock disallowed; ATP = Physical − Reserved − Allocated − Quarantine; ledger append-only, quantities-only; weighted-average valuation; human approval before any AI change to stock/price/payment/finance; external integrations placeholders/interfaces+config only, no invented vendor; responsive web UI (desktop primary), not a native mobile app; distributed microservices, PostgreSQL per service, MongoDB reporting, CQRS + outbox/inbox.

## 2. Epic map

| Epic | Name | Stories | Outcome |
|---|---|---:|---|
| E1 | Inventory integration legs L1–L13 | 9 | Stock truth: every document that moves goods posts to Inventory exactly once. |
| E2 | POS money & identity integrity | 14 | Actor, price, tax, discount, tender and invoice authority move server-side. |
| E3 | Master sync server→store→device + device provisioning | 5 | Versioned, acknowledged master data and enrolled devices; no stale-price selling. |
| E4 | Offline-first POS + handheld | 6 | Durable PWA/IndexedDB, ingestion protocol, executed conflict policy. |
| E5 | POS lifecycle completion | 13 | Shift, hold/recall, drawer ledger, blind close, X/Z, fiscal receipt, peripherals. |
| E6 | Handheld scanning | 9 | Scanner abstraction and scan receive/count/pick/dispatch/price-check/labels. |
| E7 | Billing + delivery + POD + settlement | 13 | Address→invoice→POD→COD/courier settlement as an operable cycle. |
| E8 | Replenishment, allocation, in-transit, batch/FEFO | 13 | Distribution lifecycle, batch balances, replenishment signal, valuation. |
| E9 | Domain-agnostic platform | 18 | Attributes, workflows, tenant config/flags, numbering, approvals, tax/pricing engines, templates. |
| E10 | Finance / GST posting + filing consumers | 14 | Posting rules, periods, settlement recon, GST ledger/returns/ITC. |
| E11 | Frontend module screens to 182 coverage | 34 | 160 missing + 15 partial screens, module by module, on a real identity shell. |
| E12 | Platform hardening | 13 | DLQ, observability, CI/exit proof, idempotency, event versioning, gateway, auth keys. |
| E13 | Customer / loyalty identity | 6 | Identity key, earn/redeem, campaigns, till linking, udhaar. |
| E14 | Planning / Exceptions / Reporting completion | 12 | Forecast/replenishment engines, detection+executors, KPI inputs. |
| E15 | Integration dispatcher + vendor placeholders→config | 5 | Dispatcher, typed adapters for 7 points, import/export, webhook routing. No live vendor until Babi freezes one. |
| E16 | Production completion | 4 | Subcontracting, MRP, routing/capacity, cost variance. |
| | **Total** | **188** | **212/212 raw gaps mapped (§8)** |

## 3. Adopted decisions (reversible, under Babi's 'keep implementing')

These settle the integration spec's open points (§4/§5/§7/§8) and the Returns refund-cap question, each following the spec's own recommended option / fix-at-source principle. They are **adopted for implementation, not frozen forever**: any one can be reversed by Babi's word, and the story that implements it names the reversal cost implicitly (payload/column/guard change at source). No other decision in this plan silently overrides a recorded Babi decision.

| # | Decision adopted | Implemented in | Why (spec reference) |
|---|---|---|---|
| D-A1 | **§4(a): `StoreId` required at order confirm** — fulfilling store decided at confirm; Orders rejects confirm without it | S-E1.2, S-E7.1 | Spec §4 option (a), cleanest; also settles home-delivery sourcing (DEL-02) |
| D-A2 | **L1/L2 direct post** — POS sale posts stock OUT directly, void posts IN directly; no POS reservation creation | S-E1.1 | Spec §5 L1 option (i): POS creates no reservation today; matches walk-in till reality |
| D-A3 | **L5 partial consume** — reservation quantity reducible, stays ACTIVE until zero, ledger OUT per dispatched qty | S-E1.3, S-E8.8 | Spec §5 option (i): split fulfilments are real; hold starts at confirm |
| D-A4 | **L4 was-confirmed flag** — `OrderCancelled` carries prior status / was-confirmed; draft cancel is a correct no-op, confirmed cancel releases | S-E1.3 | Spec §5 draft-cancel fix at source; prevents poison queue and stranded holds |
| D-A5 | **Returns `StoreId` required at receipt** (non-nullable) | S-E1.4 | Spec §7.2 option (a), same principle as D-A1; goods are physically in one store |
| D-A6 | **L9/L10 lines + guard** — returned `Lines` on `ReturnExchanged`/`ReturnRefunded`; fully-accounted guard (`QtyRestocked+QtyDisposed=QtyReturned`) before exchange/refund | S-E1.5 | Spec §7 option (i); ends stranded quarantine |
| D-A7 | **L11 GRN `StoreId` + cumulative cap** — copy StoreId from GRN onto supplier return + event; cumulative returns ≤ accepted qty | S-E1.6 | Spec §8 L11 recommendation (i) + cumulative cap at source |
| D-A8 | **L12/L13 event lines** — dispatch event carries `SkuId/Qty`, receipt carries `SkuId/QtyReceived`; gap = in-transit, short receipt = exception | S-E1.7, S-E8.2 | Spec §8 L12/L13 fix; manual `TransferStock` stops being the transfer quantity leg |
| D-A9 | **Refund cap on stored `ReturnedValue`** — price snapshot stored on return (lines) from source sale/order; cap + tax reversal computed from stored value, caller-declared value retired | S-E10.12 | Resolves the open Returns decision in favour of stored value over caller declaration / cross-service read |

Still genuinely Babi's to freeze when reached (not adopted here): customer identity key D-3 (S-E13.1 input), built-in GL vs external accounting D-4 — FROZEN by Babi 2026-12-20 (built-in simple traditional finance; see Slice 12 row), e-commerce build-vs-buy, vendor choices for the 7 integration points (E15), RQ-06 variants / RQ-08 UoM / 17.8 subcontracting confirmations (S-E9.8, S-E9.9, S-E16.1 inputs — plan assumes the audit's standard-practice shape until told otherwise).

## 4. 100% module Definition of Done

No module, story, or slice is '100%' until every applicable layer below is done and evidenced. This is the microservices build standard (database → EF repository → CQRS business layer → controllers → OAuth → authorization → validation → consumers → tests → exit check → frontend → docs) applied as a gate.

### 4.1 Standard checklist (every story, every module)

1. **DB:** schema/DDL change scripted, tenant-scoped, constraints/indexes enforce the invariant (not just handler checks); migration/backfill for existing rows stated.
2. **EF repository:** entity configuration, tenant query filter, concurrency token where shared state exists; no cross-service FKs.
3. **CQRS business layer:** command/query handlers with DI, domain guards in the aggregate (not only validators), derived totals never typed, failure/cancellation/reversal path for every critical transaction.
4. **Controllers/API:** thin controllers, actor from JWT (never request body), idempotency key on mutations, pagination/search server-side with visible counts (no silent caps).
5. **OAuth/authn:** interface-based auth, provider swappable, no passwords stored in the database.
6. **Authorization:** action-level permission + data-scope (tenant/store/region) enforced in handlers; maker-checker where money/stock moves.
7. **Validation:** input validation before executing logic; fail-closed on unknown master data (price/tax/customer), never silent 0/default.
8. **Consumers/events:** outbox event with complete payload (no follow-up read needed), inbox-idempotent consumer, DLQ/retry behaviour, event catalogue entry (S-E12.5).
9. **Tests in code:** domain + handler + API + validator tests, consumer redelivery/partial/missing-dependency cases, tenant-isolation case; DB-gated tests written even where they cannot run in the VM.
10. **Exit check:** scenario added to the service `*_EXIT_CHECK.md` and run on Babi's machine (or CI, S-E12.3) before the slice is called verified — code-read is not run-proof.
11. **Frontend screen:** typed client, live-first screen in the Somnetics-style shell, honest live/demo/error states, responsive desktop→tablet→phone, permission-gated nav/action.
12. **Docs:** service README/blueprint/exit-check/status updated in the same change; finished work checked in promptly or its unpushed state stated.

### 4.2 Per-module gate (what '100%' additionally means here)

| Module | 100% gate on top of §4.1 | Main epics |
|---|---|---|
| Identity 5001 | Platform admin, RS256/JWKS, invite/MFA/revocation, device registry, approval/config/numbering ownership decided | E3 E9 E12 |
| Catalog 5002 | Attributes/variants/UoM/barcodes complete; master propagation consumers live; tax/HSN effective-dated | E3 E6 E9 |
| Pricing 5003 | Rules engine + explain; POS/Orders actually consume price; Api/validator test parity | E2 E9 E12 |
| Procurement 5004 | Supplier terms, match tolerances, invoice→payable/ITC, L11 leg; PO screens | E1 E10 E11 |
| Production 5005 | Subcontracting, MRP, routing/capacity, cost variance; screens | E14 E16 E11 |
| Inventory 5006 | L1–L13 consumers, batch balances/FEFO, in-transit, valuation, DLQ; count/allocation screens | E1 E8 |
| Warehouse 5007 | Work generation, location balances, pick/pack/dispatch scan flows; screens | E6 E7 E8 E11 |
| POS 5008 | Actor/price/tax/invoice authority, shift/drawer/Z, offline ingestion, RETURNED consumer | E1–E5 |
| Orders 5009 | Store-at-confirm, ATP allocation, invoice/POD/COD/settlement; screens | E1 E7 E11 |
| Returns 5010 | Disposition legs L6–L10, stored ReturnedValue, credit note, pickup; queue screens | E1 E5 E7 E10 |
| Customer 5011 | Identity key, earn/redeem consumers, campaigns, till linking | E13 E11 |
| Finance 5012 | Posting rules, periods, settlement recon, AP/AR; screens incl. 3-way match | E10 E11 |
| GST 5013 | Ledger auto-posting, GSTR generation, ITC matching, registrations; screens | E10 E11 |
| Planning 5014 | Forecast + replenishment engines, OTB, assortment feed; screens | E8 E14 E11 |
| Exceptions 5015 | Detection consumers, executors with human gate, audit pipeline, SLA; inbox screens | E14 E11 |
| Reporting 5016 | Named KPI inputs closed, exactly-once consumers, dashlet UX + schedule | E14 E11 |
| Integration 5017 | Dispatcher worker, 7 typed adapters vs fakes, import/export, webhook routing | E15 E11 |
| Gateway 5000 | Rate-limit, readiness aggregation, contract test through all 17 prefixes | E12 |
| Frontend | 182-screen coverage (7 covered + 15 partial today → 182), identity shell, PWA/offline, a11y AA, E2E harness | E11 (+E4 E6) |

## 5. Sequenced slices (dependency-first build order)

### 5.1 Slices

| Slice | Name | Stories | Exit gate (slice is done when…) | Why here |
|---|---|---|---|---|
| 1 | **Inventory legs L1–L5** *(BUILT 2026-12-19; live exit proof owed on Babi's machine)* | S-E1.1, S-E1.2, S-E1.3 | POS sale deducts + void restores; confirm reserves at required store; cancel releases (draft = no-op); split dispatch partial-consumes. Redelivery no-ops proven in tests; exit-check lines added. | Stock truth first — ATP, replenishment, valuation and every later cycle are fiction until selling/order documents move stock. Decisions D-A1…D-A4 adopted (§3). |
| 2 | **Inventory legs L6–L13 + POS RETURNED + leg recon** *(BUILT 2026-12-19, parts A/B/C; live exit proof owed — INVENTORY §2g–§2i, POS §6)* | S-E1.4–S-E1.9 | Returns quarantine→restock/dispose incl. exchange/refund with no stranded quarantine; supplier return and transfers move stock from the document itself; sale marked RETURNED; stock↔ledger recon clean. | Completes the integration pass; returns/transfer truth unblocks POS lifecycle (E5) and distribution (E8). D-A5…D-A8. |
| 3 | **POS integrity core + FE foundation** | S-E2.1, S-E2.2, S-E2.11, S-E2.12, S-E5.1, S-E5.2, S-E11.1, S-E12.3 (start) | Actor/approver from JWT, granular permissions, store-scoped sessions, business date + close guards; shell knows the real user/role; live/demo semantics fixed; CI/exit-proof path started. | Every approval, variance and audit control is theatre until identity is real (POS-25). Small, early, unblocks trust in all later slices. |
| 4 | **Master sync + device provisioning** | S-E3.1–S-E3.5, S-E2.13 | Enrolled device bound to store/till; delta pack versioned + acked per device; recall/block push works; barcode lookup at scale; fleet health visible. | Offline and server-price authority both need a trustworthy, acknowledged master pack on the device (POS-22/HH-01). |
| 5 | **Offline-first POS + handheld** | S-E4.1–S-E4.6, S-E5.13 | PWA opens offline; IndexedDB queue cannot silently lose a paid sale; atomic ingestion with ack/reject; conflicts execute reversal/repost or exception; sync state visible in shell. | Durability + ingestion protocol together (POS-20/21); needs Slice 4 pack + Slice 3 identity. Charged price stands, masters server-wins. |
| 6 | **POS money authority + lifecycle/cash control** *(BUILT 2026-12-19, not checked in; live exit proof owed — POS §11. Partial: S-E2.6 promo rules only from pack fields until S-E9.7, S-E2.9 voucher/credit ledgers in Customer/Finance, S-E5.9/S-E5.10 thermal/peripheral rendering, S-E5.3 PIN quick-switch)* | S-E2.3–S-E2.10, S-E2.14, S-E5.3–S-E5.12 | Server price/tax/discount/promo/invoice-series/tender authority; shift, hold/recall, drawer ledger, blind close, X/Z, fiscal receipt, peripherals, training mode. | Money controls land on the identity+sync+offline foundations; thin numbering/tax slices pulled forward from E9 where needed, full engines in Slice 11. |
| 7 | **Handheld scanning** — BUILT 2026-12-19, not checked in (Babi approves check-ins) | S-E6.1–S-E6.9, S-E11.21, S-E11.23–S-E11.25 | Camera/wedge/BT one pipeline; scan receive/count/pick/dispatch/price-check/labels working, offline where contracted. | Field operations on the device/offline platform; receive/count/pick feed inventory truth from Slice 1–2. Partials: RETURN offline consumer deferred; FEFO/recall (S-E8.3), ASN/invoice depth (S-E11.2), full peripheral config (S-E5.9/10) remain. See BUILD_NOTES Slice 7. |
| 8 | **Inventory depth: distribution, batch/FEFO, replenishment, valuation** — BUILT 2026-12-20, checked in as `0af31aa1` (partials in BUILD_NOTES Slice 8: multi-line distribution doc/ASN, draft PO/transfer auto-create, POS sync ATP pre-check, work-generation consumers, Finance COGS consumer) | S-E8.1–S-E8.13 | Allocation distributes via in-transit + receipt confirmation; batch balances + FEFO/recall; replenishment signal → draft PO/transfer; WAC valuation + COGS snapshots. | Needs truthful depletion (Slices 1–2, 6–7) before signals/valuation mean anything. |
| 9 | **Billing + delivery + POD + settlement** — BUILT 2026-12-20, not checked in (partials: Finance credit-receivable release + courier/notification/AWB vendor seams placeholder-only until Slice 12/14; see BUILD_NOTES Slice 9) | S-E7.1–S-E7.13, S-E11.8 | Home order: address/slot/source → invoice → pick/pack → dispatch docs → POD/failure/RTO → partial handling → COD/courier settlement. | Operable delivery cycle on reservation/ATP truth (Slices 1, 8) and scan flows (Slice 7). |
| 10 | **Customer / loyalty identity** — BUILT 2026-12-20 (Part A + Part B), not checked in. Part A backend core S-E13.1–S-E13.4, S-E13.6 + udhaar; Part B S-E13.5 till linking (phone lookup/quick-create/consent, attach pre/post with `pos.customer.attach`, CREDIT/POINTS/COUPON tenders fail-closed, free-text credit retired), customer device-pack producer (privacy-scoped, tombstones), returns UDHAAR/POINTS refunds, S-E11.5 screens (`/app/customers` + till picker). D-3 FROZEN by Babi 2026-12-20: PHONE-FIRST identity. Partials/deferred: gift cards + liability posting → Finance Slice 12; coupon stacking → Slice 11 S-E9.7; notifications placeholder; offline coupon blocked, offline credit/points conflict-reconciled; customer pack scope ALL. See BUILD_NOTES Slice 10 Part A/B, CUSTOMER_EXIT_CHECK §7–8, POS_EXIT_CHECK Part B addendum. Permissions 81. | S-E13.1–S-E13.6, S-E11.5 | Identity key frozen, dedupe/merge; earn/redeem with reversal; till linking + udhaar limit; campaigns/coupons. | Needs POS money authority (Slice 6) so earn/redeem/credit attach to trustworthy sales. D-3 freeze is Babi input at slice start. |
| 11 | **Domain-agnostic platform** — BUILT 2026-12-20, not checked in. Identity-owned config/flags/labels, numbering with offline blocks+gaps, approval chains (maker-checker, ordered/parallel, delegation, SLA), versioned workflows, reference codes, tenant calendar/fiscal periods, industry templates as data (RETAIL default; GROCERY/APPAREL/PHARMA/MANUFACTURING/DISTRIBUTION seed config only), data scopes; Catalog attributes, tenant HSN overrides + rate resolution, UoM policy/conversion (RQ-08 adopted), variant matrix, media/kit/substitutes/lifecycle; Shared TaxEngine wired POS+Orders+preview; Pricing rules engine + quote/explain and POS promotion/coupon stacking (Slice 10 deferral closed); Inventory stock policy FEFO/FIFO/LIFO; Reporting tenant KPI formulas; `/app/admin` config UX. Permissions 81 → 84 (`platform.config.read/manage`, `platform.approval.act`), re-seed + re-login. Partials: consumer wiring for approvals/workflows/numbering/calendar/data-scopes/stock-gate/UoM-conversion/kit-explosion, step-level approval claims, JWT flags, POS online quote, variant barcode/roll-up, search feed/idempotent creates, scheduled KPI export, org/roles/invite + variant/UoM/barcode/device UI. See BUILD_NOTES Slice 11 + exit-check addenda. | S-E9.1–S-E9.18, S-E11.16, S-E11.17 | Tenant config/flags → numbering → approval chains → attributes → workflows → templates; full tax + pricing engines replace thin slices. | Order inside the slice matters: templates seed the other five. Retail keeps working as the seed configuration throughout. |
| 12 | **Finance / GST posting + filing** — BUILT 2026-12-20, not checked in. D-4 FROZEN by Babi 2026-12-20: built-in GL is book of record, scoped simple/traditional — "Rio, I want to keep it simple finance module, traditional we are not building accounting here." + "We will keep integration point for accounting data for importing and exporting" (vendor-neutral CSV/JSON export, validated idempotent import + log, account mappings). Descoped: COA hierarchy, posting-rule engine, period/year-end machinery, TDS/budget modules, consolidation (minimal traditional versions only). Partials: budget PO enforcement, gift-card till validation, failed-posting repost, dunning send, portal filing, consolidated finance/GST workbenches vs SCR catalogue. Permissions 89. See BUILD_NOTES Slice 12. | S-E10.1–S-E10.14, S-E11.3, S-E11.10 | Posting templates balance per cycle; periods lock; settlement + ITC recon case breaks; GSTR generated from ledger; stored ReturnedValue cap + computed tax reversal live. | Money chain after valuation/tax truth (Slices 6, 8, 11). |
| 13 | **Planning / Exceptions / Reporting / Production** — BUILT 2026-12-20, checked in as `1939f8bf`. Deterministic engines only. AI direction (Babi, 2026-12-20, verbatim): "We will not use python rathen we will create small agents with AI models using c#"; "We will create home grown frugal ai (SLMs)"; "We will create chatbot and AI enabled searching on content and text"; corrected "Sorry not search chatbot is user assistant while working we will build in that way" — future home-grown C# SLM agents (in-module user-assistant chatbot while working + AI search over content/text separately), no Python, no model built in Slice 13. Permissions 95. Partials: detection/actuals/audit consumers API-fed, execution appliers downstream, report delivery intent-only, 17.8 unconfirmed, consolidated Wave D workbenches. See BUILD_NOTES Slice 13. | S-E14.1–S-E14.12, S-E16.1–S-E16.4 | Forecast/replenishment engines compute; detection cases + human-gated executors; named KPIs compute from real inputs; subcontracting/MRP/costing complete. | Engines replace record-only modules once their inputs (stock, money, cases) are real. Deterministic rules only in this slice; future AI is home-grown C# SLM agents as API callers under human approval. |
| 14 | **Integration dispatcher + adapters→config + remaining frontend waves** — BUILT 2026-12-20, checked in `4589d259` (Babi: "Ok complete till 14 make logical end"; Slice 13 checked in `1939f8bf`). Signed dispatcher (HMAC, retry/backoff, DLQ, receipts, replay; config-gated transport, default off), 7 typed adapters NOT_CONFIGURED + fake contract tests (no vendor named/frozen, no live call), import/export pipeline (mapping/validation/dry-run/partial-commit/staging+event, export hash+schedule), event→webhook routing tenant-scoped, `/app/integration` admin. E-commerce build-vs-buy NOT frozen: reversible default = channel adapter, no storefront. Carry-overs closed: S-E12.1 consumer DLQ all 46 workers (retry queue+DLQ, delete old queues once), RETURN offline consumer. Frontend: onboarding/search-nav/audit/a11y/responsive-theme/i18n en+hi/shell/perf waves. Permissions 97. Partials: 182 SCR screens as consolidated workbenches, import appliers downstream, Slice 11 engine-enforcement wiring deferred (not in Slice 14 scope). See BUILD_NOTES Slice 14. | S-E15.1–S-E15.5, remaining S-E11.* | Signed dispatcher with DLQ/receipts; 7 typed adapters contract-tested vs fakes (still no live vendor); import/export pipeline; 182-screen coverage closed with a11y/i18n/perf gates. | Placeholder→config completion; adapter interfaces can be pulled forward per-slice where a cycle needs the seam (logistics Slice 9, bank/GST Slice 12). |

**Parallel tracks (not slices):** E12 platform hardening runs continuously — DLQ (S-E12.1) and observability (S-E12.2) start with Slice 2 consumers, CI/exit proof (S-E12.3) with Slice 3, RS256 (S-E12.9) before any multi-tenant exposure, idempotency/event-versioning/recon (S-E12.4–S-E12.6) gate each slice's exit. No slice is 'verified' on code-read alone (§7).

### 5.2 Frontend waves (E11 rides the slices, not a big bang)

| Wave | Screens/stories | Rides slice |
|---|---|---|
| A — Foundation | S-E11.1 shell/RBAC/live-demo/primitives/E2E; S-E11.27 caps; S-E11.28 states | 3 (caps/states complete by 6) |
| B — Sell & source | S-E11.2 Procurement, S-E11.4 Pricing, S-E11.5 Customer+till, S-E11.14 Returns queue, S-E11.15 POS remainder | 6, 10 (Procurement/Pricing screens can start at 3–4 against existing APIs) |
| C — Stock & fulfil | S-E11.6 Warehouse, S-E11.7 Inventory/count, S-E11.8 Orders/delivery/POD, S-E11.21–S-E11.26 scan/tablet/batch/receive/peripheral/offline-device UX | 7–9 |
| D — Money & govern | S-E11.3 Finance/3-way, S-E11.10 GST/recon, S-E11.11 Planning, S-E11.12 Exceptions/inbox, S-E11.13 Reporting, S-E11.9 Production | 12–13 |
| E — Configure & polish | S-E11.16 Admin, S-E11.17 domain-config, S-E11.18 onboarding, S-E11.19 integration admin, S-E11.20 search/nav, S-E11.29–S-E11.34 audit/a11y/responsive/i18n/shell/perf | 11, 14 (a11y/responsive checks apply from Wave A, formal AA pass in E) |

Coverage baseline (audit 04): 7 covered + 15 partial + 160 missing of 182 (weighted ≈8%). Each wave updates the screen inventory count; a screen counts only when its transaction completes end-to-end in the UI against the live gateway (demo-labelled fallback does not count).

### 5.3 What 'smart' means here (sequencing principles)

- **Truth chain before money chain before engines:** stock moves (Slices 1–2) → identity/money authority (3, 6) → valuation/tax/finance (8, 11–12) → forecast/detection/KPIs (13). Reversing this builds reports on fiction.
- **Fix at source, never guess downstream:** StoreId, was-confirmed, disposition lines, transfer lines are payload/entity fixes in the publishing service (D-A1…D-A8), not consumer heuristics.
- **Thin slice first, engine later:** numbering/tax/pricing get the minimum server-authority slice in Slice 6; the configurable engines arrive in Slice 11 without changing the till contract.
- **One consumer pattern, reused 13+ times:** inbox idempotency, tenant override, handler-owns-transaction, nack-on-missing-dependency, DLQ — proven by the GRN consumer, copied per leg.
- **Human approval is a feature, not a delay:** AI/detection recommendations (E14) execute only through approved executors with rollback; discount/void/refund/adjustment approvals become real in Slice 3/6.
- **No live vendor, no invented capability:** E15 delivers interfaces, config, fakes and contract tests; a vendor is wired only after Babi freezes it.

## 6. Backlog by epic

DoD column = story-specific done criteria **plus** §4.1 standard checklist. Exit = observable proof scenario.

### E1 — Inventory integration legs L1–L13 (9 stories)

*Stock truth: every document that moves goods posts to Inventory exactly once.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E1.1 | L1/L2 POS sale stock-out + void stock-back, direct post (no POS reservation) | POS-28, INV-01, MOD-Inventory-01, HH-10 | Inventory/POS | M | — (Slice 1, in progress) | Inbox-idempotent handlers+workers; PostOut/PostIn per line with BatchId; negative-stock failure nacks to exception, never silent skip | Sale completes → physical+ledger OUT down per line; void → IN back; redelivery no-op; oversell sale surfaces as failed leg, not false success |
| S-E1.2 | L3 order confirm reservation, StoreId required at confirm §4(a) | INV-02, MOD-Orders-01, MOD-Inventory-01, DEL-02 | Orders/Inventory | M | S-E1.1 pattern | Orders rejects confirm without fulfilling store; reservation per line SourceType B2B; ATP checked at confirm | Confirm with store → ACTIVE reservations; confirm without store → 4xx; insufficient ATP → explicit failure/backorder state, no phantom reservation |
| S-E1.3 | L4 cancel release (was-confirmed flag) + L5 dispatch partial consume | INV-02, MOD-Orders-03, MOD-Inventory-01 | Orders/Inventory | L | S-E1.2 | OrderCancelled carries prior status/was-confirmed; draft cancel = no-op ack, confirmed cancel releases; reservation Qty reducible, stays ACTIVE till zero, ledger OUT per dispatched qty | Order 10, dispatch 4 then 6 → stock out 4+6, reservation consumed; draft cancel acks; confirmed cancel releases hold; dispatch before L3 nacks/retries |
| S-E1.4 | L6/L7/L8 returns receipt post-IN-then-quarantine, mixed restock/dispose **[BUILT 2026-12-19]** | INV-03, MOD-Inventory-02, MOD-Returns-01 | Returns/Inventory | L | S-E1.1 pattern | Returns StoreId required at receipt; L6 IN+quarantine one txn; L7 releases restocked AND disposes disposed portion; L8 disposal posts its own OUT, no double-post | Return 10 → physical+10, quarantine+10, available unchanged; 7 restock/3 dispose → available+7, physical−3, quarantine 0; redelivery no-op |
| S-E1.5 | L9/L10 exchange/refund disposition lines + fully-accounted guard **[BUILT 2026-12-19]** | INV-03, MOD-Inventory-02, MOD-Returns-01 | Returns/Inventory | M | S-E1.4 | Lines on ReturnExchanged/ReturnRefunded; exchange/refund blocked until QtyRestocked+QtyDisposed=QtyReturned per line; L9 also posts replacement out | Exchange/refund with unaccounted lines rejected; accounted exchange restocks/disposes returned + posts new SKU out; no stranded quarantine |
| S-E1.6 | L11 supplier-return stock-out, StoreId copied from GRN + cumulative cap **[BUILT 2026-12-19]** | INV-04, MOD-Procurement-01 | Procurement/Inventory | M | S-E1.1 pattern | StoreId column+event from GRN; cumulative non-draft returns ≤ accepted qty per GRN line | Two full-qty returns against one GRN: second rejected; completed return → stock out of GRN store; redelivery no-op |
| S-E1.7 | L12/L13 transfer lines on dispatch/receipt events, in-transit gap, fence manual TransferStock **[BUILT 2026-12-19]** | INV-05, MOD-Inventory-03, MOD-Warehouse-03, INV-06 | Warehouse/Inventory | L | S-E1.1 pattern | Dispatch lines Sku/Qty out of FromStore; receipt lines QtyReceived into ToStore; shortfall = in-transit/exception; manual API no longer the transfer quantity leg (fenced/documented) | Transfer 10, receive 8 → source −10, dest +8, 2 in-transit/exception; no second manual entry needed or allowed to double-post |
| S-E1.8 | POS consumer: mark sale RETURNED + returned-qty per line on ReturnReceived **[BUILT 2026-12-19]** | POS-16, MOD-POS-02 | POS/Returns | M | S-E1.4 | First POS consumer (inbox/worker pattern); sale+line returned qty updated; repeat return of same bill/qty blocked | Return against bill → sale RETURNED, line qty tracked; second return beyond sold qty rejected |
| S-E1.9 | Leg reconciliation proof: stock↔ledger, sales↔stock, returns↔quarantine **[BUILT 2026-12-19]** | MOD-Platform-05, INV-01, INV-03, INV-05 | Inventory/Platform | M | S-E1.1–S-E1.7 | On-demand recon query as built (Inventory-owned truth; ADJUSTMENT sign recovered from source docs); scheduled runs + Exceptions casing deferred to S-E12.6 (no scheduler/consumer pattern exists yet) | Seeded break (ledger without balance move) detected and reported in response (casing deferred S-E12.6); clean day reconciles to zero breaks — both proven in handler tests 2026-12-19, live proof INVENTORY §2i |

### E2 — POS money & identity integrity (14 stories)

*Actor, price, tax, discount, tender and invoice authority move server-side.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E2.1 | Actor from JWT everywhere in POS; audit columns populated; approver authenticated | POS-25 | POS/Identity | M | — | OpenedBy/VoidedBy/ApprovedBy/ResolvedBy removed from request bodies; CurrentUserId used; manager step-up for approver; CreatedBy/UpdatedBy stamped | Forged approver GUID in body ignored/rejected; self-void blocked with real identities; audit columns non-null |
| S-E2.2 | Granular POS permissions + manager-override workflow + append-only audit log | POS-26, DOM-12 | POS/Identity | L | S-E2.1 | pos.void/discount.override/day.close/refund/drawer/reprint etc.; override credential flow; sensitive-action audit queryable by store/cashier | Cashier with pos.write-equivalent can sell but not void/close/resolve conflicts; override recorded with both actors |
| S-E2.3 | Server price authority: Pricing snapshot at line-add/completion, bounded offline edit | POS-06, MOD-POS-01, MOD-Pricing-02 | POS/Pricing | L | S-E2.1; E3 sync for offline pack | POS resolves/snapshots effective price server-side (version+explain); client UnitPrice ignored or validated; offline price edit bounded+flagged | API post with ₹0.01 price bills at master price or rejects; price change after snapshot does not alter charged price |
| S-E2.4 | Server tax determination, fail-closed, CGST/SGST/IGST/cess split, inclusive-MRP back-calc | POS-08, DOM-06 | POS/GST/Catalog | L | S-E9.6 tax engine (thin slice first) | Rate from HSN/slab+place-of-supply server-side; unknown rate blocks or manager-overrides with reason; split stored per line | Missing HSN never bills silent 0%; intra-state splits CGST+SGST, inter-state IGST; inclusive price extracts tax correctly |
| S-E2.5 | Discount authority: role % caps, reason codes, bill discount prorated to lines | POS-09, POS-06 | POS/Identity | M | S-E2.1 S-E2.2 | ApprovalLimit consulted; manager override above cap; proration preserves tax/return maths | 100% discount by cashier blocked; approved bill discount prorates and return refunds prorated amount |
| S-E2.6 | Basket promotions at till: BOGO/threshold/bundle/coupon, applied promo recorded per line | POS-07, DOM-07 | Pricing/POS | XL | S-E2.3 S-E9.7 | Whole-basket quote; stacking/exclusivity rules; promotion id/code on SaleLine | BOGO basket prices correctly, promo recorded, return of promo line refunds correct amount; manual discount no longer fakes promo |
| S-E2.7 | Invoice series: server-allocated per store+FY, offline blocks, gap report, fiscal fields | POS-29, DOM-04, POS-27 | POS/GST/Platform | L | S-E9.4 numbering (thin slice first) | Number at completion not draft; GSTIN/place-of-supply/HSN summary/e-invoice placeholder fields; uniqueness scoped tenant+store+series | Two stores/tenants bill same serial in own series without collision; abandoned draft burns no number; gap report lists missing serials |
| S-E2.8 | Tender rules: change cash-only, non-cash capped, unique e-reference, capture-before-complete, tender correction | POS-12 | POS | M | S-E2.1 | Payment remove/reverse pre-completion; AUTHORISED expiry; aggregate payment sum (no 100 cap) | UPI overpay rejected; duplicate UPI reference rejected; failed capture cannot leave completed unpaid sale |
| S-E2.9 | Voucher/credit/gift-card/coupon/wallet tender validation against ledgers | POS-13, POS-10 | POS/Customer/Finance | L | S-E13.3 S-E2.8 | Voucher balance/expiry/burn, credit customer+limit+due date+receivable, partial redemption, double-spend guard | Same voucher at two tills spends once; CREDIT without customer/limit rejected; settlement batch record per tender at close |
| S-E2.10 | Line-void audit trail + whole-void tender reversal and post-close policy | POS-14, POS-15 | POS | M | S-E2.1 S-E2.2 | Voided line retained (item/qty/value/reason/actor/approver); void reverses tenders, cash-out in session; closed-session void blocked → return path | Ring-take-cash-delete-line leaves evidence; void after close rejected with return guidance; drawer cash matches |
| S-E2.11 | Store/till consistency + user↔store scoping enforced server-side | POS-27, POS-01 | POS/Identity | M | S-E3.1 | Sale store/till must equal session's; UserStore checked; store price-list/assortment selection | Sale claiming other store than session rejected; user opening day at unassigned store rejected |
| S-E2.12 | Optimistic concurrency + aggregate queries (remove 100-row page-and-sum) | POS-32, FE-33 | POS | M | — | Version as concurrency token on sale/session; sums via aggregate SQL | Two terminals editing one draft: second gets conflict, not silent overwrite; >100 payments sale completes with correct coverage |
| S-E2.13 | Server barcode lookup at catalogue scale + weighed/embedded-price/PLU parsing | POS-05, INV-14, HH-11 | Catalog/POS/FE | M | S-E6.2 | Exact indexed barcode endpoint; embedded weight/price decode; PLU keys; not-found manager flow | Barcode beyond first 100 SKUs resolves; weighed barcode bills correct qty/price |
| S-E2.14 | Line UoM/pack/serial/expiry handling at till | POS-30, DOM-09, DOM-11 | POS/Catalog/Inventory | L | S-E9.9 S-E8.3 | Sell-UoM conversion on line, pack multiplier, serial/IMEI capture, FEFO expiry block server-side | Case barcode deducts eaches correctly once L1 lands; expired batch cannot sell; serial return verified |

### E3 — Master sync server→store→device + device provisioning (5 stories)

*Versioned, acknowledged master data and enrolled devices; no stale-price selling.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E3.1 | Device/till registration & provisioning: enrolment credential, store binding, heartbeat, version, revoke | POS-01, HH-01, FE-31 | Identity/POS/FE | L | S-E2.1 | Device identity+capability/peripheral profile; ACTIVE+store enforced at day-open/sale; unenrolled device blocked | Invented/deactivated till cannot open day; enrolled device shows store/till, version, last-seen; revoke takes effect |
| S-E3.2 | Master delta sync server→store→device: catalogue/price/tax/promo/customer/stock snapshot, version/watermark/ack | POS-22, HH-09, MOD-Catalog-01, MOD-Pricing-03 | Catalog/Pricing/POS/FE | XL | S-E3.1 | Versioned delta feed + per-device ack; effective-dating; 'till on price book vN acked at T' queryable | Price change published → device acks vN; un-acked till flagged stale; offline till sells from acked pack, not seen-products cache |
| S-E3.3 | Assortment + forced update: store listing, SKU block/recall push, stale-data alarm | POS-22, POS-27, MOD-Catalog-01 | Catalog/POS | M | S-E3.2 | Listed/delisted per store drives sellability; recall/block forces sync or blocks sale | Recalled SKU unsellable online and after forced sync offline; delisted SKU not in till pack |
| S-E3.4 | Till/device health fleet view: online, sync lag, queue depth/age/value, price-book version, last Z, printer | POS-33, FE-20 | POS/FE/Platform | M | S-E3.1 S-E3.2 S-E4.1 | Per-device health API + shell/fleet screen; ageing alarms | Till offline 2 days with queued value visible at head office without visiting store |
| S-E3.5 | Master propagation consumers: SKU/category/UoM/tax/price change → caches, POS pack, search, reporting; deactivation cascade | MOD-Catalog-01, MOD-Pricing-03, MOD-Identity-04 | Catalog/Pricing/Platform | L | S-E3.2 | Consumers for CatalogSkuUpdated/Category/Uom/tax + PricingPriceChanged/PromotionCreated; cache invalidation incl. Redis story | SKU deactivated → till pack, search and reporting reflect it; no stale sellable copy |

### E4 — Offline-first POS + handheld (6 stories)

*Durable PWA/IndexedDB, ingestion protocol, executed conflict policy.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E4.1 | PWA shell + IndexedDB durable queue for POS and stock tasks; storage failure surfaced, never silent | POS-20, HH-08, FE-29, FE-30 | FE/Platform | L | S-E3.1 | Manifest+service worker cached shell; write-confirmed before receipt; quota/age alarms; encrypted-at-rest decision recorded | Cold start offline opens till/count; clearing/quota failure alarms instead of losing paid sales silently; queue survives reload |
| S-E4.2 | Offline ingestion protocol: atomic document upload, per-till sequence, per-document ack/reject, revalidation outcome | POS-21, MOD-POS-03 | POS/FE | XL | S-E4.1 S-E2.3 S-E2.4 | Sale+lines+payments one ingestion unit; duplicate detection beyond idempotency key; price/tax/stock revalidation per line; server invoice identity returned | Partial replay cannot double-post payments; rejected document returns reason to till; ack carries server identity |
| S-E4.3 | Conflict effects executed by system + exception queue; clock-skew/business-date assignment | POS-21, FE-14, FE-30, POS-02 | POS/FE | L | S-E4.2 S-E5.1 | Masters server-wins, charged price stands, stock shortfall → exception with reversal/repost; human decision only for true exceptions | 'Resolved' conflict actually reverses/reposts; late offline sale lands in correct business date or exception, never silently changes closed Z |
| S-E4.4 | Bounded offline authority: value/count limits, stale price/stock warnings, manager override | FE-32, POS-22, HH-10, INV-12 | POS/FE | M | S-E3.2 S-E4.1 | Cache age shown at line/completion; negative-sale warning policy; override recorded | Stale-pack selling warns/blocks per policy; offline oversell queued as exception on sync |
| S-E4.5 | Offline returns (capped), count, pick-confirm, receive drafts | FE-29, HH-08 | FE/Returns/Inventory/Warehouse | L | S-E4.1 S-E4.2 | Per-screen works-offline/needs-connection contract; same ingestion pattern per document type | Count completed offline syncs once; offline return above cap blocked |
| S-E4.6 | Global sync visibility: shell badge, backoff retry, aged/failed escalation, queue export/recovery | FE-30, POS-33 | FE | M | S-E4.1 | Queued/failed/conflict counts + last-sync on every screen; FAILED not clearable without manager+export | Failed entry ages → manager escalation; queue exportable before device wipe |

### E5 — POS lifecycle completion (13 stories)

*Shift, hold/recall, drawer ledger, blind close, X/Z, fiscal receipt, peripherals.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E5.1 | Business date + store cut-off/timezone; one session per till per business date; DB-enforced single OPEN | POS-02 | POS | M | — | business_date on session; partial-unique index (till, OPEN); supervised re-open recorded | Second open same day blocked/supervised; overnight session does not absorb next-day sales; race cannot create two OPEN |
| S-E5.2 | Day open/close guards: drafts/held/offline queue/conflicts block or supervised override; completion only in OPEN session; force-close path | POS-03, POS-11 | POS/FE | M | S-E5.1 S-E4.2 | Close checks + reason/approver override; stale-session escalation | Draft completing after close rejected; close with queued offline sales blocked or explicitly overridden |
| S-E5.3 | Shift/cashier session: sign-on/off, drawer assignment, blind handover, PIN quick-switch, per-cashier tender totals | POS-04, FE-14 | POS/FE | L | S-E2.1 S-E5.1 | Shift inside day session; cashier id on every sale | Two cashiers one till: variance and voids attributable per cashier/shift |
| S-E5.4 | Hold/recall/suspend: reason, recall code/list, cross-till recall, expiry sweep, held value reporting | POS-11, FE-23 | POS/FE | M | S-E5.2 | Held state distinct from draft; excluded from X/Z, visible in held list | Suspend, recall on another till, complete; expired hold audited, not stranded |
| S-E5.5 | Drawer ledger: paid-in/out, petty, supplier payment, drop/pickup/safe, denomination count | POS-18, POS-17, MOD-POS-04 | POS/FE | L | S-E5.3 | Cash-movement entity with reason+approver; drawer-limit drop prompt | Every legitimate movement recorded; expected cash includes movements |
| S-E5.6 | Blind close + full cash reconciliation: refunds/payouts/drops/exchange/void cash-back; variance threshold/reason/approver/recount; tender-by-tender | POS-17, POS-16 | POS/Returns/FE | L | S-E5.5 S-E1.8 | Expected never pre-filled/shown before count; non-cash tenders reconciled in service | Refund day reconciles without false shortage; variance above threshold needs reason+manager sign-off |
| S-E5.7 | X/Z report: sequential Z, immutable close snapshot, tender/tax/department/cashier/void/discount/refund breakdown, reprint marking | POS-19, FE-14 | POS/Reporting | L | S-E5.6 | X interim non-resetting; Z frozen at close; PosDaySessionClosed carries/references full snapshot | Late sync/void cannot drift closed Z; reprint marked DUPLICATE with count |
| S-E5.8 | Return/exchange as till transaction: credit note, original-tender refund, exchange difference through drawer, window/no-receipt policy | POS-16, MOD-Returns-04 | Returns/POS/FE | L | S-E1.8 S-E5.6 | Return policy config (days/condition/restocking fee) enforced; bill lookup by invoice direct query | Cash refund hits expected cash; exchange difference tendered/refunded in session; out-of-window return policy-blocked |
| S-E5.9 | Fiscal receipt document: thermal 58/80mm, GSTIN/HSN/tax split, payment refs, return QR, duplicate control, email/SMS, print queue | POS-23, FE-28 | POS/FE | L | S-E2.7 S-E2.4 | One structured receipt source for print/PDF/email; printer abstraction + failure retry | Printer jam queues reprint; duplicate marked; receipt carries fiscal fields + customer when linked |
| S-E5.10 | Peripheral hooks: drawer kick on recorded events only, scale capture, customer display, terminal status, per-till profile | POS-24, FE-28 | POS/FE | L | S-E3.1 | No-sale/drawer-open permission+audit; typed weight replaced by scale capture where fitted | Drawer opens only on cash/no-sale recorded events; customer display mirrors basket/total |
| S-E5.11 | Training mode + no-sale function | POS-31, POS-24 | POS/FE | S | S-E5.3 | Training flag excluded from totals/stock/GL; no-sale reason+permission | Training sales never pollute live totals or stock |
| S-E5.12 | Till ergonomics: keyboard map/F-key tender, quick-grid/PLU, large touch targets, split basket+payment | POS-34, FE-23 | FE | M | S-E5.4 | Verified 360/768/desktop with real basket; qty stepper, tender keypad | Full sale keyboard-only; tablet till usable one-handed at peak |
| S-E5.13 | Remove demo/live duality from till paths; live/demo discrimination semantics | POS-35, FE-34 | FE | M | S-E11.1 | Demo behind seed/build flag; 401 refresh→re-login, 403, 404-empty, 5xx distinct; demo opt-in + watermark; money actions blocked in demo without ack | Expired token never shows demo as truth; server error shows error state, not demo figures |

### E6 — Handheld scanning (9 stories)

*Scanner abstraction and scan receive/count/pick/dispatch/price-check/labels.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E6.1 | Scanner abstraction: camera (BarcodeDetector/ZXing fallback) + wedge + Bluetooth HID/SPP, symbology/GS1 parsing, task-routed scan events | HH-02, FE-22 | FE/Platform | L | S-E3.1 | Torch, continuous/multi-scan, duplicate guard, permission-denied fallback, beep/vibrate; scans not focus-dependent | Phone camera, wedge and BT scanner all drive same active task; scan never lands in wrong field |
| S-E6.2 | Barcode master: multiple barcodes per SKU incl. pack/UoM, tenant uniqueness, lookup endpoint | HH-11, MOD-Catalog-02, FE-17 | Catalog/FE | M | S-E2.13 | Barcode register; weight-embedded/GS1-128 parsing | Pack barcode resolves to pack UoM; duplicate barcode across SKUs rejected |
| S-E6.3 | Scan-to-receive GRN: PO/ASN scan, product scan accumulation, batch/expiry capture+creation, QC, live variance | HH-03, FE-25, FE-27 | Procurement/FE | L | S-E6.1 S-E6.2 | Over-receipt scan guard; damage/shortage photo; putaway hand-off | Receive by scanning only; new batch created at gate with expiry; variance vs PO live |
| S-E6.4 | Scan-to-count: blind entry, scan accumulation, recount prompts, offline, variance review | HH-04, FE-21, INV-09 | Inventory/FE | L | S-E6.1 S-E8.6 S-E4.5 | Expected qty hidden; big targets/numeric keypad; progress for manager | Blind count by scan; recount queue for out-of-tolerance lines |
| S-E6.5 | Scan-to-pick/pack/dispatch: location→product verification, carton scan, manifest/transfer dispatch scan | HH-05, DEL-05 | Warehouse/Orders/FE | L | S-E6.1 S-E7.6 | Short-pick prompt flow; tote/carton identity | Wrong product/location scan blocked; dispatch only against manifest |
| S-E6.6 | Scan price-check mode: MRP/selling price/offer/stock here+nearby/batch-expiry | HH-06 | Pricing/Inventory/FE | M | S-E6.1 S-E3.2 | Dedicated mode, does not add to bill; label reprint from result | Scan shows price/offer/availability without starting a sale |
| S-E6.7 | Label printing: shelf-edge/batch/GRN/carton/shipping templates, printer abstraction (thermal/BT/ZPL/ESC-POS), reprint | HH-07, FE-14, FE-28 | FE/Platform | L | S-E3.1 | Print/reprint from receive/price-check/pick/pack/dispatch; test-print diagnostics | Shelf label reprints with current price; carton/shipping label from pack |
| S-E6.8 | Handheld task UX: task inbox per device/operator, continuous scan, feedback, glove mode, fast PIN switching | HH-12 | FE | M | S-E6.1 S-E3.1 | Receive/count/pick assignments; shared-device audit | Operator switch on shared device keeps actions attributable |
| S-E6.9 | Scan/draft stock governance: reservation or atomic server deduction, multi-till governed availability | HH-10, INV-12, POS-28 | POS/Inventory | L | S-E1.1 S-E8.9 | Policy decided per channel; offline deduction queued with oversell exception | Two tills cannot both pass ATP gate against same last unit online |

### E7 — Billing + delivery + POD + settlement (13 stories)

*Address→invoice→POD→COD/courier settlement as an operable cycle.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E7.1 | Home delivery model: address/contact/slot/serviceability/geo, fulfilling-node sourcing at confirm | DEL-02, MOD-Orders-01 | Orders | L | S-E1.2 | Store vs warehouse sourcing recorded; slot capacity | Home order confirmable only with serviceable address+slot+source |
| S-E7.2 | Order tax invoice + billing document: GST breakup, series numbering, payment record | DEL-01, MOD-Orders-02 | Orders/Finance/GST | L | S-E2.7 S-E10.6 | Invoice at dispatch/delivery per policy; credit release against invoice | Order cannot close delivered with no bill/money record |
| S-E7.3 | POD capture: recipient, signature/OTP/photo/geo, handover timestamp | DEL-03, MOD-Orders-04, FE-02 | Orders/FE | L | S-E7.1 S-E6.5 | POD per delivery, rider assignment, offline POD sync | Delivered status requires POD evidence; dispute retrievable |
| S-E7.4 | Failed delivery: reason, attempts, reattempt scheduling, RTO stock leg | DEL-03 | Orders/Inventory | M | S-E7.3 S-E1.7 pattern | RTO receipt into stock with condition/quarantine | Failed → reattempt → RTO restocks/quarantines; no phantom delivered stock |
| S-E7.5 | Partial delivery: line qty delivered/refused/damaged, derived PARTIALLY_DELIVERED, billing/charge adjustment | DEL-04 | Orders | M | S-E7.2 | Delivery lines; order status derived from lines | Split fulfilment partial refusal bills/charges only delivered qty |
| S-E7.6 | Pick/pack unification: one task from fulfilment, ordered qty on pick lines, carton/weight/dimension pack record | DEL-05, MOD-Warehouse-01 | Orders/Warehouse | L | S-E8.11 S-E6.5 | Short-pick exception + reallocation; pack feeds label+charge | Warehouse shortfall visible to Orders; pack record drives label/charge |
| S-E7.7 | Dispatch documentation: challan, e-way placeholder, shipping label/AWB, manifest, vehicle/driver/route | DEL-06, MOD-Orders-04 | Orders/Warehouse/Integration | L | S-E15.2 | Carrier config-gated placeholder; gate pass/handover | Dispatch produces challan+manifest; AWB tracked where carrier configured |
| S-E7.8 | Returns pickup / reverse logistics + exchange deliver-and-collect visit | DEL-07 | Returns/Orders | M | S-E7.1 S-E7.3 | Pickup request/slot/courier; receipt against pickup | Pickup return received against scheduled visit; exchange single visit |
| S-E7.9 | ATP allocation: sourcing split, backorder, substitution, promise date, cancel-after-pick workflow | DEL-08, INV-15 | Orders/Inventory | L | S-E1.2 S-E8.12 | AllocateAll assertion removed; allocation states explicit | Order beyond ATP splits/backorders with promise, never asserts full allocation |
| S-E7.10 | Delivery charges: rules, free threshold, distance/slot pricing, COD fee, pro-rata refund | DEL-09 | Orders/Pricing | M | S-E7.2 | Charge on invoice; refund on partial/return | Charge shown, collected, refunded correctly on partial refusal |
| S-E7.11 | Customer tracking/ETA/notifications (SMS/WhatsApp/email hooks) | DEL-10, FE-02 | Orders/Integration/FE | M | S-E15.1 S-E7.3 | Tracking view; status notifications config-gated | Customer sees dispatched/out-for-delivery/delivered with ETA |
| S-E7.12 | COD + courier settlement: collection record, remittance matching, shortage/claims, courier payable | DEL-11, DEL-01 | Orders/Finance | L | S-E7.2 S-E10.3 | COD amount per delivery; remittance recon queue | COD collected vs remitted shortfall cased; courier charge payable recorded |
| S-E7.13 | Channel/B2B ingestion contract + Finance-owned credit limit/receivable/payment capture | MOD-Orders-02 | Orders/Finance/Integration | L | S-E15.2 S-E10.4 | Marketplace/OMS placeholder contract; credit check reads Finance limit | Channel order imports with mapping queue; B2B credit blocked at Finance limit |

### E8 — Replenishment, allocation, in-transit, batch/FEFO (13 stories)

*Distribution lifecycle, batch balances, replenishment signal, valuation.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E8.1 | Allocation distribution lifecycle: multi-line distribution order → pick/pack → dispatch in-transit → store receipt confirmation + variance | INV-06, INV-15 | Inventory/Warehouse | XL | S-E1.7 S-E8.11 | Channel earmark completable; ASN; short/over receipt handling; no teleport | Allocated stock not sellable at destination until receipt confirmed; variance cased |
| S-E8.2 | In-transit bucket + visibility across allocation/transfer/RTO | INV-05, INV-06 | Inventory | M | S-E1.7 S-E8.1 | In-transit qty in ATP maths + stock view; ageing in-transit alarm | Dispatched-not-received qty visible in neither store's available, but in in-transit |
| S-E8.3 | Batch balances + FEFO/FIFO, expiry sale-block, near-expiry alerts, recall→quarantine + trace to sales | INV-07, DOM-11, FE-25 | Inventory/Catalog/POS | XL | S-E6.3 | Batch qty per store; ledger BatchId validated for tracked SKUs; recall propagation | Expired/recalled batch unsellable everywhere; FEFO picks earliest expiry; recall traces affected sales |
| S-E8.4 | Replenishment parameters per SKU×store: reorder point, min/max, safety stock, lead time, presentation qty | INV-08, FE-26, MOD-Planning-02 | Planning/Inventory/FE | M | — | Config UI + import; supplier lead time feed (S-E10.14) | Low-stock triggers before ATP=0 at configured point |
| S-E8.5 | Replenishment signal engine: ATP+in-transit+demand → suggestion → approved draft PO/transfer with linkage | INV-08, MOD-Planning-02 | Planning/Procurement/Inventory | L | S-E8.4 S-E1.1 (truthful depletion) | Human approval retained; approval creates document, not just status | Approved suggestion becomes linked draft PO/transfer; signal uses post-sale ATP |
| S-E8.6 | Cycle-count integrity: system snapshot, blind count, freeze/partial, recount, variance approval/SoD, full-line posting, location/batch count | INV-09, FE-21 | Inventory | L | S-E6.4 | SystemQty never caller-supplied; no 100-line cap | Count variance posts fully with approval above tolerance; recount reachable |
| S-E8.7 | Stock adjustment control: SoD from JWT, value/qty threshold tiers, batch/location dimension | INV-10 | Inventory/Identity | M | S-E2.1 S-E9.5 | Creator≠approver enforced; reason-code master retained | Self-approved adjustment rejected; large adjustment needs higher tier |
| S-E8.8 | Reservation expiry worker + partial release/consume + per-channel TTL policy | INV-11, MOD-Inventory-05 | Inventory | M | S-E1.3 | Scheduled sweep with audit; POS minutes, B2B/OMS hours-days | Expired hold releases automatically; partial release keeps remainder held |
| S-E8.9 | Server-side ATP enforcement at POS completion + governed availability across channels; offline oversell exception | INV-12, HH-10 | Inventory/POS/Orders | L | S-E1.1 S-E6.9 | Backend checks stock, FE gate is advisory only | API sale beyond ATP rejected/exceptioned online; offline oversell exceptions on sync |
| S-E8.10 | Location-level balances reconciled to store balance; short-pick exception workflow | INV-13, MOD-Warehouse-02 | Warehouse/Inventory | L | S-E8.11 | Bin/zone hierarchy+capacity; pick/putaway move location qty | Location quantities sum to store balance; short pick creates exception/count trigger |
| S-E8.11 | Work generation + distribution planning: GRN→putaway, order→pick, assortment-driven allocation/replenishment, distribution plan document | INV-15, MOD-Warehouse-01, MOD-Planning-03 | Warehouse/Planning/Inventory | XL | S-E7.6 | Location suggestion zone/velocity/FEFO; assortment listing drives flows | GRN creates putaway task; allocated order creates pick task; delisted SKU not replenished |
| S-E8.12 | Allocation/ATP policy config: channel priority, safety stock, over-allocation rules | MOD-Inventory-05 | Inventory/Planning | M | S-E8.4 S-E9.3 | Policy per tenant/channel/store, audited | Channel priority decides scarce-stock allocation deterministically |
| S-E8.13 | Valuation: weighted-average cost per SKU/store, COGS feed to Finance, valuation snapshots for Reporting | MOD-Inventory-04 | Inventory/Finance/Reporting | XL | S-E1.1–S-E1.7 S-E10.1 | Gate G1 weighted average (not FIFO); ledger quantities-only retained, valuation separate | Sale/return/adjustment update WAC+COGS; K12/K52 valuation snapshots produced |

### E9 — Domain-agnostic platform (18 stories)

*Attributes, workflows, tenant config/flags, numbering, approvals, tax/pricing engines, templates.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E9.1 | Custom attributes: tenant-defined per entity, typed/validated/required, searchable (JSONB+GIN or EAV), API+reporting dimensions | DOM-01, FE-17 | Platform/Catalog/FE | XL | S-E9.3 | SKU/customer/supplier/order extension without schema change per industry | New attribute defined in admin, captured on SKU, searchable, reported — no code deploy |
| S-E9.2 | Configurable workflows/state machines: states/transitions/guards/required-fields per document per tenant, versioned, retail flows as seed | DOM-02 | Platform | XL | S-E9.3 S-E9.5 | Current lifecycles preserved as seed definitions; migration path per aggregate | Tenant adds approval state to PO flow by config; existing flow unchanged by default |
| S-E9.3 | Tenant config + feature flags: typed keys, defaults, per-store override, server+JWT/UX evaluation, audit | DOM-03, FE-17 | Identity/Platform/FE | L | — | Prerequisite for one build many verticals | Flag off hides/blocks feature server-side and in UX; change audited |
| S-E9.4 | Numbering service: series per tenant/store/document/FY, prefix/padding/reset, atomic allocation, offline blocks, gap audit | DOM-04, POS-29 | Platform | L | S-E9.13 | Replaces caller-supplied numbers in 7+ create commands | Concurrent creates never duplicate; offline block exhaustion alarms; gaps reportable |
| S-E9.5 | Approval-chain engine: amount bands, ordered/parallel approvers, maker-checker, delegation, escalation/SLA, audit; wire PO/refund/adjustment/price/budget/AI | DOM-05, FE-16 | Identity/Platform | XL | S-E2.1 S-E9.3 | approval_limits actually read by consuming services | PO above band routes to second approver; delegation/escalation recorded |
| S-E9.6 | Tax determination engine: HSN/slab effective-dated, place-of-supply, inclusive/exclusive, cess, reverse charge, rounding | DOM-06, POS-08, MOD-GST-01 | Catalog/GST/POS/Orders/Procurement | XL | S-E9.16 | Single engine called by POS/Orders/Procurement; caller tax rate never accepted | Same SKU intra/inter-state taxes correctly in all three document types |
| S-E9.7 | Pricing rules engine: conditions, stacking/priority/exclusivity, BOGO/bundle/threshold, list precedence, simulation/explain | DOM-07, POS-07 | Pricing | XL | S-E2.3 | 'Why this price' explain output; golden cases | Overlapping promotions resolve by policy with explain trace |
| S-E9.8 | Variant matrix: attribute axes, generated child SKUs with own barcode/price/stock, parent inheritance | DOM-08, FE-17 | Catalog | L | S-E6.2 | Apparel/footwear size×colour | Variant children sell/stock/price independently; parent roll-up reports |
| S-E9.9 | UoM policy: stock/purchase/sale UoM per SKU, conversion applied at GRN/POS/order/production, fractional rules; settle RQ-08 | DOM-09, POS-30 | Catalog/Inventory/POS/Procurement | L | S-E9.1 | base_uom_id NOT NULL decision recorded with policy | Buy case, stock each, sell each/kg conversions reconcile in ledger |
| S-E9.10 | Industry template packs: retail/grocery/apparel/pharma/manufacturing/distribution seed masters/tax/reasons/workflows/numbering/dashboards/flags; versioned provisioning | DOM-10, MOD-Identity-04 | Platform/Identity | XL | S-E9.1–S-E9.5 S-E9.14 | Tenant provisioning from template; template upgrade path | New grocery tenant provisioned with weight/PLU/expiry config, no code change |
| S-E9.11 | Industry stock policies as config: batch/serial per SKU, FEFO/FIFO/LIFO, expiry alerts/blocks, recall trace | DOM-11, INV-07 | Inventory/Catalog | M | S-E8.3 S-E9.3 | Pharma/grocery policy switchable per tenant/SKU | Serial-tracked SKU requires serial at sale; FEFO tenant picks earliest expiry |
| S-E9.12 | Action-level permissions + data-scope (store/region/warehouse) enforcement in handlers | DOM-12, POS-26 | Identity/Platform | L | S-E2.2 | Permission seeding per template; scope in queries, not just UI | Store-scoped user cannot read/act on other store via API |
| S-E9.13 | Tenant calendar: fiscal-year definition, period open/close/lock, currency/rounding, store timezone, language | DOM-13, MOD-Planning-04, MOD-Finance-02 | Platform/Finance/GST/Planning | L | S-E9.3 | One calendar shared by Finance/GST/Planning; free-text fiscal_year retired | Period lock blocks back-dated posting in all modules consistently |
| S-E9.14 | Reference-data service for extensible code lists with tenant additions | DOM-14 | Platform | M | S-E9.3 | Data statuses extensible; true state machines stay in S-E9.2 | Tenant adds reason code/status label without DDL change |
| S-E9.15 | Tenant KPI/report definitions: formula over components, custom dimensions incl. attributes, scheduled export | DOM-15, MOD-Reporting-04 | Reporting | L | S-E9.1 S-E14.9 | Definitions runtime-editable with validation | Tenant KPI defined, computed, exported on schedule |
| S-E9.16 | Global-vs-tenant master ownership: HSN tenant override with effective dating; consistent ownership rule | DOM-16, MOD-Catalog-03 | Catalog | M | S-E9.6 | Global HSN unique constraint revisited per decision | Tenant rate override effective-dated without breaking other tenants |
| S-E9.17 | Catalog completeness: media, kit/bundle, substitutes, lifecycle status, search index feed, idempotent creates | MOD-Catalog-02, MOD-Catalog-04 | Catalog | L | S-E3.5 | Kit explosion policy for stock/price | Discontinued SKU unsellable but returnable; kit sells with component stock effect |
| S-E9.18 | Tax slab/HSN effective-dated update/end-date with audit + rate-change impact preview | MOD-Catalog-03, DOM-16 | Catalog/GST | M | S-E9.6 | Create-only limitation removed | Rate change previews affected SKUs/documents before effective date |

### E10 — Finance / GST posting + filing consumers (14 stories)

*Posting rules, periods, settlement recon, GST ledger/returns/ITC.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E10.1 | Finance posting-rule engine: event→journal templates (POS, GRN/invoice, returns, COGS/adjustment, loyalty, settlement), account determination | MOD-Finance-01, DEL-01 | Finance | XL | S-E8.13 S-E9.13 | D-4 GL freeze input; human approval for AI finance changes retained | POS day, GRN match, refund each post balanced journals; failed posting queue visible |
| S-E10.2 | Accounting periods: open/close/lock, year-end, back-dating control | MOD-Finance-02, DOM-13 | Finance | M | S-E9.13 | Period calendar shared, not free text | Closed period rejects posting; year-end roll-forward reconciles |
| S-E10.3 | Bank/card/UPI settlement reconciliation: statement import placeholder, auto-match, unmatched queue | MOD-Finance-03, FE-08, DEL-11 | Finance/Integration | L | S-E15.2 S-E5.6 | Tender batch totals from POS/Orders matched to settlement | Short-settlement detected per till/batch, unmatched cased |
| S-E10.4 | AP/AR ageing, dunning, payment proposal/run with approval, TDS, statements | MOD-Finance-04 | Finance | L | S-E10.1 S-E9.5 | Ageing buckets; payment run maker-checker | Overdue AR aged/dunned; supplier payment run approved before release |
| S-E10.5 | Budget check modes warn/block on PO/expense + variance feed | MOD-Finance-05 | Finance/Procurement | M | S-E10.1 S-E9.5 | Budget no longer planning-figure-only | PO breaching budget warns/blocks per config |
| S-E10.6 | GST ledger auto-posting from POS/Orders/Procurement/Returns with place-of-supply + HSN summary | MOD-GST-01, DOM-06 | GST | L | S-E9.6 S-E2.4 | No caller-stated CGST/SGST/IGST accepted | Day sales produce GST ledger + HSN summary matching invoices |
| S-E10.7 | GSTR-1/3B generation, validation, JSON export, ARN tracking; e-invoice/e-way placeholder with retry/cancel windows | MOD-GST-02 | GST/Integration | XL | S-E10.6 S-E15.2 | Portal flow config-gated; no invented vendor behaviour | Return generated from ledger, validation errors listed, filing status tracked |
| S-E10.8 | ITC: GSTR-2B import, line matching, eligibility/reversal (180-day, blocked credit), mismatch→Exceptions | MOD-GST-03 | GST/Exceptions | L | S-E10.6 S-E10.10 | Matching rule explicit, line items retained | 2B mismatch cased; ineligible ITC reversed with audit |
| S-E10.9 | GST registration masters: GSTIN validation, per-state registration, composition/regular scheme | MOD-GST-04 | GST/Identity | M | S-E9.6 | Scheme drives tax engine | Invalid GSTIN rejected; composition tenant taxes per scheme |
| S-E10.10 | Procurement invoice matched/approved → Finance payable + ITC trigger, duplicate-invoice guard | MOD-Procurement-02 | Procurement/Finance/GST | M | S-E10.1 S-E10.6 | 3-way match outcome drives payable | Matched invoice creates payable once; duplicate supplier invoice blocked |
| S-E10.11 | Returns money legs: refund settlement, GST credit note, loyalty clawback consumers | MOD-Returns-03, POS-16 | Returns/Finance/GST/Customer | L | S-E10.1 S-E10.6 S-E13.2 | ReturnRefunded consumed by Finance/GST/Customer | Refund settles, credit note reverses tax, points clawed back — all traceable to return |
| S-E10.12 | Refund cap on stored ReturnedValue: price snapshot on return lines from source sale/order, tax reversal computed | MOD-Returns-02 | Returns/POS/Orders | M | S-E1.8 | Adopted decision: stored ReturnedValue (see §3); caller-declared value retired | Refund above stored returned value rejected; tax reversal computed, not declared |
| S-E10.13 | POS day-close settlement + GST invoice register consumers | MOD-POS-04, POS-19 | POS/Finance/GST | M | S-E5.7 S-E10.1 | PosDaySessionClosed consumed; cash/tender settlement feed | Closed Z posts settlement + invoice register without re-typing |
| S-E10.14 | Supplier terms masters (price lists, lead time, MOQ, rating) + configurable 3-way match tolerances/auto-match/exception routing | MOD-Procurement-03, MOD-Procurement-04 | Procurement/Planning/Exceptions | L | S-E8.4 | Contact-JSON supplier master replaced/extended; portal/EDI placeholder contract | PO price/lead-time suggested from terms; match within tolerance auto-matches, outside cases |

### E11 — Frontend module screens to 182 coverage (34 stories)

*160 missing + 15 partial screens, module by module, on a real identity shell.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E11.1 | FE foundation: claims-driven shell, permission-gated routes/actions, role landing, approver picker, live/demo semantics, grid/form/queue primitives, E2E harness | FE-15, FE-34, FE-41, FE-42, POS-35 | FE/Identity | XL | S-E2.1 S-E2.2 | Real tenant/company/store/role/user; logout/session-expiry/switch store; component catalogue | Cashier lands on till, cannot open owner screens; expired token re-logins, never demo |
| S-E11.2 | Procurement screens SCR-030…039: suppliers, requisitions, RFQ comparison, PO list/form/detail/print/approval | FE-04 | FE/Procurement | XL | S-E11.1 | Typed client; Receive no longer depends on out-of-band PO creation | PO created+approved in UI then received against |
| S-E11.3 | Finance screens SCR-116…128 incl. 3-way match workbench SCR-119, payments, AP/AR, notes, period close, P&L/BS, cash/bank book | FE-01 | FE/Finance | XL | S-E11.1 S-E10.1 S-E10.10 | Failed-posting queue surfaced | GRN+PO+invoice matched in UI → payable visible |
| S-E11.4 | Pricing & promotions screens SCR-074…080: lists, price-change approval/effective dating, promotions, markdown/override log | FE-05 | FE/Pricing | L | S-E11.1 S-E9.7 | Price set/scheduled/approved/audited in UI | Approved price change reaches till pack with effective date |
| S-E11.5 | Customer & loyalty screens SCR-109…115 + till picker (phone search, quick-create, attach, points/udhaar, redeem) | FE-06, FE-24, POS-10 | FE/Customer/POS | L | S-E11.1 S-E13.5 | customerId:null removed; CREDIT against real customer+limit | Customer attached at till, points/udhaar shown, credit sale limited |
| S-E11.6 | Warehouse screens SCR-055…064: putaway, locations, batch/expiry, trace, pick-&-pack, dispatch/handover, transfers, snapshot | FE-03 | FE/Warehouse | XL | S-E11.1 S-E6.5 S-E8.11 | Scan-verify, short-pick, tote/carton, manifest/gate pass | Pick-pack-dispatch completed in UI by scan |
| S-E11.7 | Inventory screens beyond check SCR-065…073: ledger+valuation, reservations, allocation, reorder config, count/variance, adjustment approval | FE-12, FE-21, FE-26 | FE/Inventory | XL | S-E11.1 S-E8.4 S-E8.6 | Holds reducing ATP visible/manageable; blind count UI | Reservation/allocation/count/adjustment managed without API calls |
| S-E11.8 | Orders & delivery screens SCR-092…101: orders, B2B credit gate, OMS import/mapping, fulfilment, tracking, rider, POD, failed/COD, closure | FE-02, DEL-10 | FE/Orders | XL | S-E11.1 S-E7.3 S-E7.12 | Delivery/POD UX first-class | Order → fulfil → POD → COD recon completed in UI |
| S-E11.9 | Production screens SCR-042…054: BOM+versions, work orders, capacity, issue, confirmation/FG, QC, scrap, subcontracting, costing/close | FE-07 | FE/Production | XL | S-E11.1 S-E16.1 | MAKE SKUs manufacturable in UI | Work order issued, confirmed, costed, closed in UI |
| S-E11.10 | GST & recon screens SCR-129…136: summary, ITC workbench, e-invoice/e-way queues, GSTR prep, bank/gateway recon, case detail | FE-08 | FE/GST/Finance | L | S-E11.1 S-E10.7 S-E10.8 | Filing/recon surface behind till tax | ITC mismatch worked and resolved in UI |
| S-E11.11 | Planning screens SCR-021…029: forecast versions/runs/WAPE, assortment, OTB, markdown, replenishment queue, learn/replan log | FE-09 | FE/Planning | L | S-E11.1 S-E14.1 S-E8.5 | Approve→PO/transfer from queue | Replenishment proposal approved into draft PO in UI |
| S-E11.12 | Exceptions/AI/recall screens SCR-175…182 + single approvals inbox with human approval + outcome | FE-10, MOD-Exceptions-04 | FE/Exceptions | L | S-E11.1 S-E14.5 S-E14.6 | Void/refund/PO/price/adjustment approvals in one inbox | AI recommendation approved/rejected with outcome recorded; recall worked |
| S-E11.13 | Reporting screens SCR-137…162: KPI/executive dashboards, R01…R24 filters/drill-down/export/schedule, dashlet config per role | FE-11, MOD-Reporting-04 | FE/Reporting | XL | S-E11.1 S-E14.9 | Period switch live; getDashboards wired; per-card live state | Report filtered, drilled to document, exported; dashlets configurable |
| S-E11.14 | Returns queue screens SCR-102/105/106/108: list/search, inspection/disposition work queue, disposal/supplier-return approval, credit-note register | FE-13 | FE/Returns | M | S-E11.1 S-E5.8 | Yesterday's return findable/resumable | Return resumed from queue without re-entering bill |
| S-E11.15 | POS remainder screens: label print/verify SCR-088, conflict detail SCR-090, store expenses/audit SCR-091, shift/cash-drop, bill register/reprint | FE-14 | FE/POS | M | S-E5.3 S-E6.7 S-E4.3 | Bill register as own screen with direct invoice search | Conflict detail shows server-vs-device values; bill reprint controlled |
| S-E11.16 | Admin/org screens SCR-001…008: company/store/warehouse hierarchy, roles/permissions matrix, approval matrix/limits, reason codes, team invite/user admin | FE-16 | FE/Identity | L | S-E11.1 S-E9.5 | Nav placeholders replaced; invite saves with role assignment | Store+role+user created and permission-gated in UI |
| S-E11.17 | Domain-config UX: attributes, variants, UoM conversions, tax edit, barcode register, custom fields, workflow/approval/numbering/template config, device masters | FE-17, DOM-01, DOM-08 | FE/Platform/Catalog | XL | S-E9.1–S-E9.10 S-E11.1 | stores.json replaced by masters; HSN/slabs editable per policy | Non-grocery domain configured without code (with E9) |
| S-E11.18 | Onboarding: real email verification, persisted business/shop setup, team invites, resumable backend checklist | FE-18 | FE/Identity | M | S-E11.16 S-E9.10 | Demo verify-any-code removed | New tenant provisioned end-to-end through UI |
| S-E11.19 | Integration admin SCR-163…174: dashboard, config, failure queue/retry, channels, devices/peripherals, audit, import/export centre, health | FE-19, FE-35, FE-37 | FE/Integration | L | S-E15.1–S-E15.4 S-E11.1 | Placeholder vendors configurable from UI | Failed webhook retried from UI; import validation report shown |
| S-E11.20 | Global search + permission/module-registry nav + real health/sync status + breadcrumbs/recent/favourites | FE-20, POS-33 | FE | M | S-E11.1 S-E3.4 | Cross-entity SKU/barcode/bill/PO/customer/order search, keyboard nav | Ctrl-K finds bill by invoice number; shell health is real |
| S-E11.21 | Scanning UX everywhere: camera+wedge on receive/count/pick/pack/return/label-verify, GS1/weighed parsing, feedback | FE-22, HH-02 | FE | L | S-E6.1 | Duplicate guard, torch, permission fallback | Camera scan works on phone/tablet in each field flow |
| S-E11.22 | Tablet/handheld till fitness: ≥44px targets, quick-grid, stepper/weigh entry, tender keypad, shortcut map, held bills, customer display state | FE-23, POS-34 | FE/POS | M | S-E5.12 | Verified 768px and 360px with real basket | Peak sale completed on tablet without desktop layout |
| S-E11.23 | Batch creation + trace UI: create at GRN, expiry alerts, FEFO hint, recall trace SCR-057/058/181/182 | FE-25, INV-07 | FE/Inventory/Procurement | M | S-E6.3 S-E8.3 | Perishables never receive into no/stale batch by default | Batch created at GRN; recall traces forward to sales |
| S-E11.24 | Receive depth UI: ASN/appointment, supplier-invoice capture, damage photo, putaway hand-off, QC-reject supplier return, scan counting | FE-27, HH-03 | FE/Procurement/Warehouse | M | S-E6.3 S-E11.2 | Invoice capture feeds 3-way match | Gate invoice captured and matched later without re-entry |
| S-E11.25 | Peripheral UX: thermal templates/reprint, drawer kick, scale, terminal states, label printer, per-till config + diagnostics | FE-28, POS-24 | FE/POS | M | S-E5.9 S-E5.10 S-E6.7 | Test-print/diagnostics per till | Peripherals configured/tested per till from UI |
| S-E11.26 | Offline/device UX: PWA install, offline snapshot+staleness, shell sync badge, conflict detail, device enrol/revoke, per-device config | FE-29, FE-30, FE-31, FE-32 | FE/Platform | L | S-E3.1 S-E4.1–S-E4.6 | Which-till-am-I always visible; shared-browser queues isolated | Device enrolled by QR/code, blocked unenrolled, sync state visible everywhere |
| S-E11.27 | Remove silent pagination caps: server search/pagination, showing X of Y, direct bill lookup, typeahead, server aggregates | FE-33, INV-14, POS-32 | FE/Platform | L | S-E2.12 S-E2.13 | Till 20 / returns 1,000 / day 1,000 / stock 1,000 / PO 20 / HSN 100 caps gone or visible | Day sales total correct beyond 1,000 bills; till search finds beyond first 20 |
| S-E11.28 | Error/loading/empty states: route boundaries, skeletons, 403/404 in shell, retry+support reference | FE-36, FE-34 | FE | M | S-E11.1 | Gateway 500 = honest error, never demo/crash | 500/403/404/empty each render correct state with next action |
| S-E11.29 | Audit/history UX: who/when/what timelines on masters/prices/stock/bills/approvals, change log, exportable audit | FE-37, MOD-Exceptions-03 | FE/Platform | M | S-E14.7 S-E11.19 | SCR-014/020/171/172 covered | Price change history answers who/when/old/new |
| S-E11.30 | Accessibility WCAG 2.2 AA: focus ring, skip link, form errors, live regions, contrast, keyboard-only flows, reduced motion, 200% zoom | FE-38 | FE | L | S-E11.1 | Screen-reader test on till flow; a11y checks in CI | Sell/return/receive keyboard-only; focus visible; contrast passes |
| S-E11.31 | Responsive depth: per-flow tablet/phone layouts, full-width grids+column chooser/density, light/dark toggle, print styles | FE-39 | FE | M | S-E11.22 | Not just stacking; wide ERP screens used | Approval on phone, grid on desktop, theme persisted per user |
| S-E11.32 | i18n/locale: framework en+Hindi/regional first, one Indian number/date formatter, config-driven labels | FE-40, DOM-13 | FE/Platform | M | S-E9.13 | Shop-floor screens localised first | Count/pick/till usable in Hindi; formats consistent |
| S-E11.33 | Shell polish: notification/approval drawer, user menu, environment label from config, starter assets removed, landing decision | FE-43 | FE | S | S-E11.1 S-E11.12 | Bell/avatar functional | Logout/profile/theme from user menu; env label truthful |
| S-E11.34 | FE performance: lookup caching+invalidation, dedupe, bundle budget per route, asset policy | FE-44 | FE | M | S-E11.1 | Revisit as grids/reports land; budgets in CI | Typeahead/lookups cached; route bundles within budget |

### E12 — Platform hardening (13 stories)

*DLQ, observability, CI/exit proof, idempotency, event versioning, gateway, auth keys.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E12.1 | Consumer DLQ + retry budget + poison quarantine + replay tooling for all workers | MOD-Inventory-06, MOD-Platform-01 | Platform/Inventory | L | S-E1.9 | Nack-requeue-forever removed everywhere | Poison message quarantined, alerted, replayable after fix; queue not blocked |
| S-E12.2 | Observability: OpenTelemetry traces/metrics/logs, correlation gateway→service→consumer, outbox/inbox lag + DLQ dashboards, alerting | MOD-Platform-01, POS-33 | Platform | L | S-E12.1 | Health beyond liveness+DB | One sale traced till→POS→Inventory→Finance; lag alert fires |
| S-E12.3 | CI with ephemeral Postgres/Mongo/RabbitMQ, full suite + consumer contract tests; exit-check queue cleared | MOD-Platform-02, MOD-Gateway-03 | Platform | L | — | DB tests no longer skip-only; gateway contract test all 17 prefixes | CI red on consumer contract break; 17 exit checks run or superseded by CI proof |
| S-E12.4 | Uniform idempotency on all mutating endpoints + consumer inbox everywhere | MOD-Platform-03, MOD-Catalog-04, MOD-Customer-04 | Platform | L | S-E12.3 | Catalog/Pricing/Customer/GST/Planning/Exceptions/Integration creates included | Retry of any create/mutation replays original, never duplicates |
| S-E12.5 | Event schema versioning + compatibility policy + event catalogue owner/consumer registry; classify 103 unconsumed events | MOD-Platform-04 | Platform | M | S-E1.1–S-E1.7 payload fixes | Informational vs missing-leg classification recorded | Payload change versioned; every event has owner+consumer-or-reason |
| S-E12.6 | Scheduled reconciliation jobs per cycle (stock↔ledger, sales↔cash↔GL, points↔liability, GST, settlement) → Exceptions cases | MOD-Platform-05 | Platform/Exceptions | L | S-E1.9 S-E10.1 S-E13.2 | Blueprint non-negotiable implemented | Seeded break in each cycle cased with refs; clean cycle zero breaks |
| S-E12.7 | Gateway hardening: rate-limit/quota, request-id/access log, CORS, compression, multi-replica, aggregated OpenAPI, per-route perm pre-check, readiness aggregation, circuit/timeout/retry | MOD-Gateway-01, MOD-Gateway-02 | Gateway | L | S-E12.2 | Tenant routing headers | Tenant quota enforced; downstream down shows in readiness, not false healthy |
| S-E12.8 | Platform admin + tenant lifecycle: provision/suspend/offboard/export, support impersonation with audit | MOD-Identity-01 | Identity | L | S-E9.10 | Cross-tenant concept explicit, gated | Tenant suspended blocks login/API; impersonation audited |
| S-E12.9 | Auth key management: RS256+JWKS, rotation, per-service audience, secret management | MOD-Identity-02 | Identity/Platform | L | S-E12.3 | Shared HMAC key retired | One service key leak cannot forge other tenants/users; rotation without downtime |
| S-E12.10 | IdP freeze (Keycloak per exit check), invite flow, MFA policy, session revocation, login audit→Exceptions | MOD-Identity-03, FE-18 | Identity | L | S-E12.9 | INVITED status gets invite command; JIT-link policy explicit | Invite→accept→MFA→revoke session works; login anomalies cased |
| S-E12.11 | Identity downstream consumers: tenant seed, deactivation/permission-change cache+session revocation | MOD-Identity-04, DOM-10 | Identity/Platform | M | S-E3.5 S-E9.10 | Redis invalidation story implemented | Deactivated user loses access promptly everywhere |
| S-E12.12 | Test parity: Pricing Api/validator + golden effective-price cases; Identity Api/validator; cross-tenant isolation tests all services | MOD-Pricing-01, MOD-Identity-05 | Pricing/Identity/Platform | M | S-E12.3 | Promotion overlap, store vs central, expiry boundaries | Cross-tenant read = 404 proven per service; price golden cases green |
| S-E12.13 | Price-change approval via chains + scheduled apply + rollback from price_history | MOD-Pricing-04, DOM-05 | Pricing | M | S-E9.5 S-E11.4 | Single-step approval retired | Scheduled price applies/rolls back with audit |

### E13 — Customer / loyalty identity (6 stories)

*Identity key, earn/redeem, campaigns, till linking, udhaar.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E13.1 | Customer identity key freeze (D-3): dedupe/merge, consent+preferences, privacy export/erase | MOD-Customer-01 | Customer | L | — decision input | Phone-until-Phase-5 replaced by frozen key; uniqueness enforced | Duplicate phone customers merge without losing points/history; erase/export honoured |
| S-E13.2 | Loyalty earn consumer on PosSaleCompleted: configurable per-rupee/tier/exclusions, expiry job, liability feed to Finance | MOD-Customer-02, POS-10 | Customer/POS/Finance | L | S-E11.5 S-E10.1 | ExpirePoints caller scheduled; earn reversed on void/return | Sale earns, void/return claw back, expiry runs, liability reconciles |
| S-E13.3 | Redeem tender: points/coupon/gift-card at till with reversal | POS-10, POS-13, MOD-Customer-03 | Customer/POS | M | S-E2.9 S-E13.2 | Partial redeem, balance check, double-spend guard | Points redeem once; void restores points |
| S-E13.4 | Campaigns/segments/coupons: issuance, targeting, redemption linkage (unblocks K28/K29/K46) | MOD-Customer-03 | Customer/Pricing/Reporting | L | S-E13.1 S-E9.7 | Coupon identity validated at till (S-E2.9) | Campaign coupon issued to segment, redeemed, reported |
| S-E13.5 | Till customer linking: phone/QR lookup, attach before/after sale, udhaar balance+limit, walk-in one tap | POS-10, FE-24, FE-06 | POS/Customer/FE | M | S-E13.1 S-E11.5 | OTP/consent where needed; free-text credit reference removed | Credit sale only against identified customer within limit |
| S-E13.6 | Points mutation idempotency (earn/redeem/adjust) | MOD-Customer-04, MOD-Platform-03 | Customer | S | S-E12.4 | Till retry cannot double-earn | Replayed earn/redeem is no-op |

### E14 — Planning / Exceptions / Reporting completion (12 stories)

*Forecast/replenishment engines, detection+executors, KPI inputs.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E14.1 | Forecast engine: actuals consumer (POS/Orders/Returns netting), methods as config, WAPE/Bias computed | MOD-Planning-01 | Planning | XL | S-E1.1 S-E8.5 | Forecast qty no longer caller-stated only | Forecast generated from actuals with measured accuracy |
| S-E14.2 | Replenishment engine completion: reorder/min-max/safety/lead-time over ATP → approved suggestion → draft PO consumer | MOD-Planning-02, INV-08 | Planning/Procurement | L | S-E8.4 S-E8.5 | Suggestion never just record/approve | Approved suggestion creates draft PO in Procurement |
| S-E14.3 | OTB enforcement vs PO commitments + assortment→allocation feed | MOD-Planning-03, INV-15 | Planning/Inventory/Warehouse | M | S-E8.11 | OTB cap enforced warn/block per config | PO breaching OTB flagged/blocked; assortment drives allocation |
| S-E14.4 | Shared planning calendar + period granularity config | MOD-Planning-04, DOM-13 | Planning/Platform | S | S-E9.13 | Free-text period retired | Planning/Finance/GST periods align |
| S-E14.5 | Detection rules + consumers: adjustment/price/void/cash-variance/match/forecast-error, severity/routing; deterministic rules only | MOD-Exceptions-01 | Exceptions | XL | S-E2.2 S-E5.6 S-E10.8 | Rule registry; future home-grown C# SLM agents as API callers (Babi 2026-12-20, no Python), human approval retained | Void/cash-variance anomalies case automatically with severity |
| S-E14.6 | Approved-recommendation executors per type (price/stock/payment/finance) with human gate, before/after, rollback | MOD-Exceptions-02 | Exceptions/Platform | XL | S-E14.5 S-E9.5 | MarkExecuted no longer external paperwork | Approved price recommendation executes and rolls back; unapproved never executes |
| S-E14.7 | Platform audit pipeline: every service publishes who/what/before/after → Exceptions; tamper-evidence/retention | MOD-Exceptions-03, FE-37 | Platform/Exceptions | L | S-E12.2 | Audit append-only end-to-end | Master/price/stock/bill change traceable in one place |
| S-E14.8 | Case SLA timers, escalation, duplicate correlation, auto-close policy | MOD-Exceptions-04, FE-10 | Exceptions | M | S-E14.5 | Assign/investigate/resolve/close + SLA | Breached SLA escalates; duplicate cases correlate |
| S-E14.9 | Reporting KPI input closure: valuation, GST lines, Exceptions cases, campaigns, store masters (open date/area) for K03/K10/K12/K25/K28–K30/K37/K46/K50–K52 | MOD-Reporting-01 | Reporting | XL | S-E8.13 S-E10.6 S-E14.5 S-E13.4 | Each named KPI gets input or stays explicitly out-of-scope with reason | Named KPIs compute from real inputs, not demo constants |
| S-E14.10 | RECORDED completeness + backfill/recompute + stale-snapshot scheduler/alerting (K06 margin, K07/K39 GL costs) | MOD-Reporting-02 | Reporting/Finance | L | S-E8.13 S-E10.1 | Component completeness tracked per KPI | Margin KPI computes with COGS; stale snapshot alerts |
| S-E14.11 | Reporting consumer exactly-once under redelivery/concurrency + rebuild-from-scratch per tenant | MOD-Reporting-03 | Reporting | M | S-E12.4 | Mongo consistency proof | Redelivery does not double-count; tenant rebuild reproduces snapshots |
| S-E14.12 | Dashlet UX completion + scheduled email/export via Integration | MOD-Reporting-04, FE-11, DOM-15 | Reporting/FE/Integration | M | S-E11.13 S-E15.1 | Dashboards/dashlets beyond API-only | Dashlet configured per role; report delivered on schedule |

### E15 — Integration dispatcher + vendor placeholders→config (5 stories)

*Dispatcher, typed adapters for 7 points, import/export, webhook routing. No live vendor until Babi freezes one.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E15.1 | Webhook dispatcher worker: HMAC-signed payloads, retry/backoff, DLQ, delivery receipts, config-gated per system | MOD-Integration-01 | Integration | L | S-E12.1 | Log-only dispatcher replaced; placeholder-safe | Configured endpoint receives signed event; failure retries then DLQs with receipt trail |
| S-E15.2 | Typed adapter interfaces for 7 external points (payment, marketplace/OMS, logistics, e-invoice/e-way, bank, SSO, import/export) + contract tests vs fakes | MOD-Integration-02 | Integration | XL | S-E15.1 | Vendor freeze remains Babi decision; no invented vendor functionality | Each point callable via interface+config; fake contract tests green; no live vendor call |
| S-E15.3 | Import/export pipeline: upload, mapping templates incl. attributes, validation report, partial-commit policy, export scheduling | MOD-Integration-03, FE-35 | Integration/FE | L | S-E9.1 S-E11.19 | Jobs no longer lifecycle-record-only | SKU/price import dry-runs, reports errors, commits valid rows per policy |
| S-E15.4 | Event→webhook subscription routing from anaya.events, tenant scoping, payload versioning | MOD-Integration-04, MOD-Platform-04 | Integration/Platform | M | S-E15.1 S-E12.5 | Domain events fan out automatically per subscription | Subscribed tenant receives only its events, versioned payload |
| S-E15.5 | Integration config/failure/health UX wiring (with S-E11.19) | FE-19, MOD-Integration-01 | Integration/FE | M | S-E15.1 S-E11.19 | Failure queue retry from UI | Operator retries failed delivery and sees health without DB access |

### E16 — Production completion (4 stories)

*Subcontracting, MRP, routing/capacity, cost variance.*

| Story | Title / scope | Gap IDs | Module | Size | Depends on | Definition of done (specific) | Exit check |
|---|---|---|---|---|---|---|---|
| S-E16.1 | Subcontracting flow: material issue, challan/job-work GST, receipt+scrap/by-product, costing, Inventory stock legs (settle 17.8) | MOD-Production-01 | Production/Inventory/GST | XL | S-E1.1 pattern S-E10.6 | Record-only send/receive/close replaced | Material to subcontractor and FG back move stock+GST correctly |
| S-E16.2 | Production actuals → Planning consumer + MRP explosion from BOM+demand | MOD-Production-02, MOD-Planning-01 | Production/Planning | L | S-E14.1 | Work-order events consumed | Demand explodes to material requirements; actuals feed forecast |
| S-E16.3 | Routing/operations, work-centre capacity/load, scheduling, WIP per operation | MOD-Production-03 | Production | L | — | CalendarJson parsed/used | Capacity board shows load; WIP tracked per operation |
| S-E16.4 | Cost variance: standard vs actual material/labour/overhead roll-up → Finance valuation + K06 margin | MOD-Production-04, MOD-Inventory-04 | Production/Finance/Reporting | L | S-E8.13 S-E10.1 | ProductionCost computed, not recorded | WO close produces variance + valuation input |

## 7. Risks, assumptions, and honest limits

| # | Risk / assumption | Impact on this plan | Mitigation in plan |
|---|---|---|---|
| R1 | **Exit checks unrun on Babi's machine** — 17 service exit checks queued; only Identity green there so far; local PostgreSQL auth / SDK build state last reported unresolved | Every 'PRESENT' in the audits is code-evidence, not run-evidence; Slice 1–2 legs may surface runtime defects in the base services | S-E12.3 CI + exit-check gate per slice (§4.1.10); no slice called verified until run; keep Babi-machine unblock as the first verification step |
| R2 | **`dotnet test` cannot run in this VM** (per task constraints / environment) | Tests are written-in-code proof only until CI/Babi machine runs them; handler logic verified by reading, not execution | Write DB-gated + unit tests with each story; CI ephemeral Postgres/Mongo/RabbitMQ (S-E12.3); state run status honestly per slice |
| R3 | **No live vendor** for payment/marketplace/logistics/e-invoice/bank/SSO (placeholder rule) | Delivery charges/POD/settlement/GST filing can be built to interface+fake, not proven against a real carrier/gateway/portal | E15 typed adapters + contract tests vs fakes; config-gated; vendor freeze is explicit Babi decision before any live wiring |
| R4 | **Human approval for AI** stock/price/payment/finance changes is non-negotiable | Detection/recommendation value arrives slower; executors must be built per type | Deterministic rules first (S-E14.5), human-gated executors with rollback (S-E14.6); no auto-execution path in design |
| R5 | **Negative stock disallowed** (Gate G1) + offline selling | Offline tills can oversell against stale packs; L1 posting can fail after goods left | Bounded offline authority (S-E4.4), oversell exception queue (S-E8.9), server ATP online (S-E6.9); failure is visible, never silent |
| R6 | **Weighted-average valuation** (Gate G1, not FIFO) has no home today; ledger is quantities-only | Margin/COGS/KPI truth waits for S-E8.13; batch FEFO (physical) must not be confused with valuation method | Valuation as separate module/snapshot (S-E8.13); FEFO governs picking, WAC governs cost — stated in both stories |
| R7 | Open freezes: customer identity D-3, GL D-4, RQ-06/08, 17.8 subcontracting, M01 sign-off markers | Slices 10–13 start with a decision input; building ahead of it risks rework | Adopted decisions (§3) cover only the integration pass; freeze points named at slice starts; standard-practice shape assumed and flagged |
| R8 | XL stories (whole frontend modules, engines, templates) hide sub-slice risk | Estimates coarse; a single XL can stall a slice | Split XL before starting (§1); frontend waves (§5.2) sequence screens inside modules; screen counts updated per wave |
| R9 | Multi-tenancy exposure before RS256 (shared HMAC key today) | One leaked service key forges any tenant/user | S-E12.9 before external/multi-tenant exposure; tenant-isolation tests (S-E12.12) per service |
| R10 | Assumption: audits' code reading (2026-12-19) is current; Slice 1 L1–L5 already in progress may change payloads | Story scopes for E1 may already be partly built or altered when picked up | Re-verify emit sites/handlers at story start (spec §6 pattern); update this backlog's story status rather than re-auditing from zero |

## 8. Coverage appendix — every raw gap → story

### 8.1 Verification method (honest)

Gap IDs were extracted from the four audit parts by regex (`POS|INV|DEL|HH|DOM|FE-<nn>` and `MOD-<Service>-<nn>`), yielding **212 unique IDs** (01: 35 POS · 02: 15 INV + 11 DEL + 12 HH = 38 · 03: 16 DOM + 79 MOD = 95 · 04: 44 FE; 35+38+95+44 = 212). Stories were authored with explicit gap-ID lists; coverage below is **generated from those story lists**, not hand-typed. Independent check: extracting the same regex from this file's backlog section (§6 story tables, i.e. before this appendix, so the appendix cannot inflate the count) and set-comparing against the 212 audit IDs — **result at delivery (2026-12-19): 212/212 present in story tables, 0 missing, 0 invented; 188 unique story IDs, no duplicates.** A gap appearing in multiple stories is intentional where backend + frontend + platform each own a part (e.g. FE-34 in S-E5.13 and S-E11.1); the first-listed story is the primary owner in slice order.

**Coverage: 212/212 gap IDs mapped to ≥1 of 188 stories.**

#### DEL (11 gaps)

| Gap | Story (stories) |
|---|---|
| DEL-01 | S-E7.2, S-E7.12, S-E10.1 |
| DEL-02 | S-E1.2, S-E7.1 |
| DEL-03 | S-E7.3, S-E7.4 |
| DEL-04 | S-E7.5 |
| DEL-05 | S-E6.5, S-E7.6 |
| DEL-06 | S-E7.7 |
| DEL-07 | S-E7.8 |
| DEL-08 | S-E7.9 |
| DEL-09 | S-E7.10 |
| DEL-10 | S-E7.11, S-E11.8 |
| DEL-11 | S-E7.12, S-E10.3 |

#### DOM (16 gaps)

| Gap | Story (stories) |
|---|---|
| DOM-01 | S-E9.1, S-E11.17 |
| DOM-02 | S-E9.2 |
| DOM-03 | S-E9.3 |
| DOM-04 | S-E2.7, S-E9.4 |
| DOM-05 | S-E9.5, S-E12.13 |
| DOM-06 | S-E2.4, S-E9.6, S-E10.6 |
| DOM-07 | S-E2.6, S-E9.7 |
| DOM-08 | S-E9.8, S-E11.17 |
| DOM-09 | S-E2.14, S-E9.9 |
| DOM-10 | S-E9.10, S-E12.11 |
| DOM-11 | S-E2.14, S-E8.3, S-E9.11 |
| DOM-12 | S-E2.2, S-E9.12 |
| DOM-13 | S-E9.13, S-E10.2, S-E11.32, S-E14.4 |
| DOM-14 | S-E9.14 |
| DOM-15 | S-E9.15, S-E14.12 |
| DOM-16 | S-E9.16, S-E9.18 |

#### FE (44 gaps)

| Gap | Story (stories) |
|---|---|
| FE-01 | S-E11.3 |
| FE-02 | S-E7.3, S-E7.11, S-E11.8 |
| FE-03 | S-E11.6 |
| FE-04 | S-E11.2 |
| FE-05 | S-E11.4 |
| FE-06 | S-E11.5, S-E13.5 |
| FE-07 | S-E11.9 |
| FE-08 | S-E10.3, S-E11.10 |
| FE-09 | S-E11.11 |
| FE-10 | S-E11.12, S-E14.8 |
| FE-11 | S-E11.13, S-E14.12 |
| FE-12 | S-E11.7 |
| FE-13 | S-E11.14 |
| FE-14 | S-E4.3, S-E5.3, S-E5.7, S-E6.7, S-E11.15 |
| FE-15 | S-E11.1 |
| FE-16 | S-E9.5, S-E11.16 |
| FE-17 | S-E6.2, S-E9.1, S-E9.3, S-E9.8, S-E11.17 |
| FE-18 | S-E11.18, S-E12.10 |
| FE-19 | S-E11.19, S-E15.5 |
| FE-20 | S-E3.4, S-E11.20 |
| FE-21 | S-E6.4, S-E8.6, S-E11.7 |
| FE-22 | S-E6.1, S-E11.21 |
| FE-23 | S-E5.4, S-E5.12, S-E11.22 |
| FE-24 | S-E11.5, S-E13.5 |
| FE-25 | S-E6.3, S-E8.3, S-E11.23 |
| FE-26 | S-E8.4, S-E11.7 |
| FE-27 | S-E6.3, S-E11.24 |
| FE-28 | S-E5.9, S-E5.10, S-E6.7, S-E11.25 |
| FE-29 | S-E4.1, S-E4.5, S-E11.26 |
| FE-30 | S-E4.1, S-E4.3, S-E4.6, S-E11.26 |
| FE-31 | S-E3.1, S-E11.26 |
| FE-32 | S-E4.4, S-E11.26 |
| FE-33 | S-E2.12, S-E11.27 |
| FE-34 | S-E5.13, S-E11.1, S-E11.28 |
| FE-35 | S-E11.19, S-E15.3 |
| FE-36 | S-E11.28 |
| FE-37 | S-E11.19, S-E11.29, S-E14.7 |
| FE-38 | S-E11.30 |
| FE-39 | S-E11.31 |
| FE-40 | S-E11.32 |
| FE-41 | S-E11.1 |
| FE-42 | S-E11.1 |
| FE-43 | S-E11.33 |
| FE-44 | S-E11.34 |

#### HH (12 gaps)

| Gap | Story (stories) |
|---|---|
| HH-01 | S-E3.1 |
| HH-02 | S-E6.1, S-E11.21 |
| HH-03 | S-E6.3, S-E11.24 |
| HH-04 | S-E6.4 |
| HH-05 | S-E6.5 |
| HH-06 | S-E6.6 |
| HH-07 | S-E6.7 |
| HH-08 | S-E4.1, S-E4.5 |
| HH-09 | S-E3.2 |
| HH-10 | S-E1.1, S-E4.4, S-E6.9, S-E8.9 |
| HH-11 | S-E2.13, S-E6.2 |
| HH-12 | S-E6.8 |

#### INV (15 gaps)

| Gap | Story (stories) |
|---|---|
| INV-01 | S-E1.1, S-E1.9 |
| INV-02 | S-E1.2, S-E1.3 |
| INV-03 | S-E1.4, S-E1.5, S-E1.9 |
| INV-04 | S-E1.6 |
| INV-05 | S-E1.7, S-E1.9, S-E8.2 |
| INV-06 | S-E1.7, S-E8.1, S-E8.2 |
| INV-07 | S-E8.3, S-E9.11, S-E11.23 |
| INV-08 | S-E8.4, S-E8.5, S-E14.2 |
| INV-09 | S-E6.4, S-E8.6 |
| INV-10 | S-E8.7 |
| INV-11 | S-E8.8 |
| INV-12 | S-E4.4, S-E6.9, S-E8.9 |
| INV-13 | S-E8.10 |
| INV-14 | S-E2.13, S-E11.27 |
| INV-15 | S-E7.9, S-E8.1, S-E8.11, S-E14.3 |

#### MOD-Catalog (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Catalog-01 | S-E3.2, S-E3.3, S-E3.5 |
| MOD-Catalog-02 | S-E6.2, S-E9.17 |
| MOD-Catalog-03 | S-E9.16, S-E9.18 |
| MOD-Catalog-04 | S-E9.17, S-E12.4 |

#### MOD-Customer (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Customer-01 | S-E13.1 |
| MOD-Customer-02 | S-E13.2 |
| MOD-Customer-03 | S-E13.3, S-E13.4 |
| MOD-Customer-04 | S-E12.4, S-E13.6 |

#### MOD-Exceptions (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Exceptions-01 | S-E14.5 |
| MOD-Exceptions-02 | S-E14.6 |
| MOD-Exceptions-03 | S-E11.29, S-E14.7 |
| MOD-Exceptions-04 | S-E11.12, S-E14.8 |

#### MOD-Finance (5 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Finance-01 | S-E10.1 |
| MOD-Finance-02 | S-E9.13, S-E10.2 |
| MOD-Finance-03 | S-E10.3 |
| MOD-Finance-04 | S-E10.4 |
| MOD-Finance-05 | S-E10.5 |

#### MOD-GST (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-GST-01 | S-E9.6, S-E10.6 |
| MOD-GST-02 | S-E10.7 |
| MOD-GST-03 | S-E10.8 |
| MOD-GST-04 | S-E10.9 |

#### MOD-Gateway (3 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Gateway-01 | S-E12.7 |
| MOD-Gateway-02 | S-E12.7 |
| MOD-Gateway-03 | S-E12.3 |

#### MOD-Identity (5 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Identity-01 | S-E12.8 |
| MOD-Identity-02 | S-E12.9 |
| MOD-Identity-03 | S-E12.10 |
| MOD-Identity-04 | S-E3.5, S-E9.10, S-E12.11 |
| MOD-Identity-05 | S-E12.12 |

#### MOD-Integration (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Integration-01 | S-E15.1, S-E15.5 |
| MOD-Integration-02 | S-E15.2 |
| MOD-Integration-03 | S-E15.3 |
| MOD-Integration-04 | S-E15.4 |

#### MOD-Inventory (6 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Inventory-01 | S-E1.1, S-E1.2, S-E1.3 |
| MOD-Inventory-02 | S-E1.4, S-E1.5 |
| MOD-Inventory-03 | S-E1.7 |
| MOD-Inventory-04 | S-E8.13, S-E16.4 |
| MOD-Inventory-05 | S-E8.8, S-E8.12 |
| MOD-Inventory-06 | S-E12.1 |

#### MOD-Orders (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Orders-01 | S-E1.2, S-E7.1 |
| MOD-Orders-02 | S-E7.2, S-E7.13 |
| MOD-Orders-03 | S-E1.3 |
| MOD-Orders-04 | S-E7.3, S-E7.7 |

#### MOD-POS (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-POS-01 | S-E2.3 |
| MOD-POS-02 | S-E1.8 |
| MOD-POS-03 | S-E4.2 |
| MOD-POS-04 | S-E5.5, S-E10.13 |

#### MOD-Planning (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Planning-01 | S-E14.1, S-E16.2 |
| MOD-Planning-02 | S-E8.4, S-E8.5, S-E14.2 |
| MOD-Planning-03 | S-E8.11, S-E14.3 |
| MOD-Planning-04 | S-E9.13, S-E14.4 |

#### MOD-Platform (5 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Platform-01 | S-E12.1, S-E12.2 |
| MOD-Platform-02 | S-E12.3 |
| MOD-Platform-03 | S-E12.4, S-E13.6 |
| MOD-Platform-04 | S-E12.5, S-E15.4 |
| MOD-Platform-05 | S-E1.9, S-E12.6 |

#### MOD-Pricing (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Pricing-01 | S-E12.12 |
| MOD-Pricing-02 | S-E2.3 |
| MOD-Pricing-03 | S-E3.2, S-E3.5 |
| MOD-Pricing-04 | S-E12.13 |

#### MOD-Procurement (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Procurement-01 | S-E1.6 |
| MOD-Procurement-02 | S-E10.10 |
| MOD-Procurement-03 | S-E10.14 |
| MOD-Procurement-04 | S-E10.14 |

#### MOD-Production (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Production-01 | S-E16.1 |
| MOD-Production-02 | S-E16.2 |
| MOD-Production-03 | S-E16.3 |
| MOD-Production-04 | S-E16.4 |

#### MOD-Reporting (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Reporting-01 | S-E14.9 |
| MOD-Reporting-02 | S-E14.10 |
| MOD-Reporting-03 | S-E14.11 |
| MOD-Reporting-04 | S-E9.15, S-E11.13, S-E14.12 |

#### MOD-Returns (4 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Returns-01 | S-E1.4, S-E1.5 |
| MOD-Returns-02 | S-E10.12 |
| MOD-Returns-03 | S-E10.11 |
| MOD-Returns-04 | S-E5.8 |

#### MOD-Warehouse (3 gaps)

| Gap | Story (stories) |
|---|---|
| MOD-Warehouse-01 | S-E7.6, S-E8.11 |
| MOD-Warehouse-02 | S-E8.10 |
| MOD-Warehouse-03 | S-E1.7 |

#### POS (35 gaps)

| Gap | Story (stories) |
|---|---|
| POS-01 | S-E2.11, S-E3.1 |
| POS-02 | S-E4.3, S-E5.1 |
| POS-03 | S-E5.2 |
| POS-04 | S-E5.3 |
| POS-05 | S-E2.13 |
| POS-06 | S-E2.3, S-E2.5 |
| POS-07 | S-E2.6, S-E9.7 |
| POS-08 | S-E2.4, S-E9.6 |
| POS-09 | S-E2.5 |
| POS-10 | S-E2.9, S-E11.5, S-E13.2, S-E13.3, S-E13.5 |
| POS-11 | S-E5.2, S-E5.4 |
| POS-12 | S-E2.8 |
| POS-13 | S-E2.9, S-E13.3 |
| POS-14 | S-E2.10 |
| POS-15 | S-E2.10 |
| POS-16 | S-E1.8, S-E5.6, S-E5.8, S-E10.11 |
| POS-17 | S-E5.5, S-E5.6 |
| POS-18 | S-E5.5 |
| POS-19 | S-E5.7, S-E10.13 |
| POS-20 | S-E4.1 |
| POS-21 | S-E4.2, S-E4.3 |
| POS-22 | S-E3.2, S-E3.3, S-E4.4 |
| POS-23 | S-E5.9 |
| POS-24 | S-E5.10, S-E5.11, S-E11.25 |
| POS-25 | S-E2.1 |
| POS-26 | S-E2.2, S-E9.12 |
| POS-27 | S-E2.7, S-E2.11, S-E3.3 |
| POS-28 | S-E1.1, S-E6.9 |
| POS-29 | S-E2.7, S-E9.4 |
| POS-30 | S-E2.14, S-E9.9 |
| POS-31 | S-E5.11 |
| POS-32 | S-E2.12, S-E11.27 |
| POS-33 | S-E3.4, S-E4.6, S-E11.20, S-E12.2 |
| POS-34 | S-E5.12, S-E11.22 |
| POS-35 | S-E5.13, S-E11.1 |

---

*End of backlog. Status 2026-12-19: Slice 1 (L1–L5) and Slice 2 (L6–L13 + POS RETURNED + leg recon, S-E1.4–S-E1.9) BUILT in code under adopted decisions D-A1…D-A9; live exit-check proof still owed on Babi's machine (INVENTORY §2f–§2i, POS §6, RETURNS §7, PROCUREMENT §2b, WAREHOUSE §3b) — no slice is 'verified' until those run. Next action: Slice 3 (POS integrity core + FE foundation: S-E2.1, S-E2.2, S-E2.11, S-E2.12, S-E5.1, S-E5.2, S-E11.1, S-E12.3 start), each story gated by §4.1 and verified by its exit check run — not by code-read alone.*

*Slice 3 status update 2026-12-19 (built in code, not pushed, live proof
owed): S-E2.1, S-E2.2, S-E2.12, S-E5.1, S-E5.2 BUILT (JWT actor/approver
step-up via manager token header, 15 granular pos.* permissions, catalog
53, append-only pos_audit_log + query, version concurrency token → 409,
aggregate payment/expected-cash sums, server business_date + partial-unique
one-OPEN index, supervised re-open, close guards + force-close override,
completion only in OPEN session). S-E2.11 BUILT except store
price-list/assortment selection (waits on S-E3.1 device provisioning,
Slice 4). S-E11.1 PARTIAL: claims-driven shell, permission-gated nav, role
landing, live/demo discrimination, POS client actor contract — primitives,
component catalogue, E2E harness, switch-store, full route gating, logout
wiring remain. S-E12.3 STARTED: CI workflow (backend build gate, POS
schema on fresh Postgres, frontend gates; dotnet test continue-on-error
until pre-existing failures clear). S-E2.3/S-E2.4 remain Slice 6 as
planned. Verified here: full solution Release 0/0; POS+Identity harness
241/12 pre-existing/25 skip; frontend tsc + vitest 150/150 + lint + build
green. Live proof: POS_EXIT_CHECK §8b on Babi's machine. Next: Slice 4
(master sync + device provisioning) after check-in approval.*

*Slice 4 status update 2026-12-19 (built in code, not pushed, live proof
owed): S-E3.1 BUILT (enrolled_devices in POS, one-time enrolment code →
device credential, hashes only, ACTIVE+store+till enforced at day-open
and sale, revoke/reissue, heartbeat, pos.device.read/manage, catalog
55). S-E3.2 BUILT except customer/stock pack producers (protocol +
entity types reserved; customer identity key not assumed): versioned
master_changes feed + master_pack_items projection + snapshot/delta/ack,
stale flag, effective-dating in payload. S-E3.3 BUILT (store assortment
LISTED/DELISTED/BLOCKED/RECALLED, forced tombstones, sale-line
sellability). S-E3.4 BUILT except ageing alarms/escalation (fleet API +
/app/devices screen; queue figures heartbeat-reported until Slice 5).
S-E3.5 PARTIAL: Catalog/Pricing master events enriched + POS propagation
consumer into pack incl. deactivation cascade + Catalog cache clear;
search-index/reporting propagation deferred (no search index exists).
S-E2.11 remainder BUILT (store price-list assignment + device override +
assortment selection). S-E2.13 BUILT backend (PLU + partial unique
barcode/PLU indexes, exact lookup endpoint, embedded weight/price
EAN-13, manager-flow 404); till FE scan wiring to lookup is a follow-on,
multiple barcodes remain S-E6.2. Adopted reversible decisions: pack +
devices owned by POS; store with assortment rows sells only LISTED;
embedded prefixes 21=weight g / 22=price paise; enrolment 72h, stale
24h, online 5min. Verified here: full solution Release 0/0; harness 9/9
new backend facts; frontend tsc + vitest 156/156 + lint + build green.
Live proof: POS_EXIT_CHECK §9 + CATALOG_EXIT_CHECK Slice 4 on Babi's
machine. ci.yml still unpushed (workflow permission). Next: Slice 5
(offline-first POS + handheld) after check-in approval.*

*Slice 5 status update (2026-12-19): BUILT, not checked in. S-E4.1
BUILT (PWA manifest/service worker/offline shell; IndexedDB durable
queue write-confirmed with quota alarms + legacy migration; master
pack on device; encrypted-at-rest decision recorded — browser/OS +
revocable credential, no app encryption). S-E4.2 BUILT (atomic batch
ingestion, per-device sequence, per-document ack/reject, payload-hash
duplicate detection, price/tax/sellability revalidation, server
identity in ack). S-E4.3 BUILT (typed conflicts, executed resolution
accept/repost/reverse, late sale on business date without rewriting
closed Z, clock-skew/sequence-gap conflicts, Exceptions case per
conflict). S-E4.4 BUILT (value/count/pack-age limits, warnings,
manager override recorded; adopted defaults in BUILD_NOTES). S-E4.5
PARTIAL: RETURN capped + COUNT/RECEIVE_DRAFT/PICK_CONFIRM ingest
exactly once with event; capture UI for RETURN/COUNT; downstream
posting consumers in owning modules deferred. S-E4.6 BUILT (shell
sync badge, backoff, 24h/72h escalation, export + manager-guarded
FAILED clear, fleet ingestion truth). S-E5.13 BUILT (demo explicit
opt-in ANAYA_DEMO=1, watermark + acknowledgement, unreachable =
offline/error, 401 refresh-once, 403/404/5xx distinct). Verified:
solution Release 0/0; harness 11/11 new backend facts; frontend tsc +
vitest 155/155 + lint + next build green. Live proof POS_EXIT_CHECK
§10 on Babi's machine. Next: Slice 6 after check-in approval.*

## Program close-out — Slices 1–14 (logical end, Babi 2026-12-20)

Babi 2026-12-20: "Ok complete till 14 make logical end." The Anaya
strengthening program (gap analysis + 16-epic/188-story backlog,
2026-12-19) is closed at Slice 14. This is a logical end of the build
program, **not a claim of 100%**: what is built, what is partial or
deferred, and what is owed on Babi's side are named honestly below.
All slices are build/harness-verified in the build VM (full solution
Release 0 warnings/0 errors; Slice 14 reflection harness 41/41;
frontend tsc/Vitest 188/188/ESLint/next build green); none of Slices
1–14 has live proof yet — that runs on Babi's machine (see owed list).

### Slice state

| Slice | Scope | Commit |
|---|---|---|
| 1 | Inventory integration legs L1–L5 (stock moves on sale/return/transfer) | `a8b705d7` |
| 2 | Inventory legs L6–L13 + POS RETURNED + reconciliation | `a62cd08a` |
| 3 | POS integrity | `2a64c445` |
| 4 | Master sync server → stores → device + device provisioning | `3d2521c9` |
| 5 | Offline-first PWA till + ingestion | `650fd374` |
| 6 | POS money authority (server price/tax, discount caps, serials, split tender, shift, hold/recall, drawer, blind Z) | `fc9585c1` |
| 7 | Handheld scanning/registering with store deduction + device code layer | `ea70cc38` |
| 8 | Inventory depth (in-transit, batches/FEFO/recall, replenishment, cycle count, reservations, weighted-average valuation) | `0af31aa1` |
| 9 | Billing + home delivery/POD + COD/courier settlement | `848ddc98` |
| 10 | Customer phone-first identity, loyalty, coupons, udhaar | `c0daacac` |
| 11 | Domain-agnostic platform (settings/flags/terminology, numbering, approvals, workflows, fiscal calendar, industry templates, TaxEngine, pricing/promotion engine) | `dfe028b8` |
| 12 | Simple traditional Finance/GST + accounting import/export point; gift-card/loyalty subledgers | `b015213f` |
| 13 | Planning/Exceptions/Reporting/Production deterministic engines | `1939f8bf` |
| 14 | Integration dispatcher/adapters placeholders, consumer DLQ (46 workers), offline RETURN consumer, remaining frontend (onboarding/search/audit/a11y/i18n/shell/perf); permission catalog 97 | `4589d259` |

### Built vs partial/deferred (honest state)

Built: the full retail cycle in code — masters, catalog/pricing,
procurement, production, inventory (ATP, ledger, batches, valuation),
warehouse, POS online + offline with money authority, orders, returns,
customer/loyalty/udhaar, delivery/POD/settlement, simple Finance/GST,
planning/exceptions/reporting engines, domain-agnostic platform
engines, integration dispatcher + import/export pipeline — across 17
services + gateway, PostgreSQL per service, outbox/inbox events,
permission catalog at 97 codes.

Partial / deferred, explicitly not done:

- The 182-screen SCR catalogue is covered as consolidated module
  workbenches, not 182 individual screens.
- Slice 11 engine-enforcement wiring: several platform engines
  (approvals, workflows, numbering, fiscal calendar, data scopes,
  stock-policy gate, UoM/kit) exist but are not yet enforced by the
  aggregates that should consume them.
- Import commit stages rows + emits an event; owning-service appliers
  (Catalog/Customer/Inventory) are the follow-on.
- Global search is module registry + entity routing (phone/barcode/
  document); there is no cross-entity server search index.
- Hindi (i18n) covers shell/shop-floor strings, not every screen.
- All 7 external integration points (payment, marketplace/OMS,
  logistics, e-invoice/e-way, bank, SSO, import/export) are typed
  `NOT_CONFIGURED` placeholders with fake contract tests — no vendor
  named, frozen, or called live. Email/SMS sending is likewise a
  placeholder; report delivery can route via webhooks only.
- E-commerce build-vs-buy is **not frozen**: the reversible Slice 14
  default is channel adapter only (marketplace order ingestion exists
  from Slice 9); no storefront was built.
- Consumer DLQ replay is RabbitMQ republish (runbook in
  INTEGRATION_EXIT_CHECK); no in-app DLQ browser for consumer queues.
- Held deletion: dead code `LoyaltyHelpers.cs` remains on GitHub (the
  snapshot push route cannot delete; it still compiles).

### Owed on Babi's side

- CI: add `.github/workflows/ci.yml` himself or grant the GitHub App
  workflow permission (pushes of that file are rejected 403; CI does
  not run until then). Binary PWA icons (`icon-192.png`,
  `icon-512.png`) likewise still local-only — add them to GitHub.
- Live proof for Slices 1–14 on his machine: PostgreSQL DDL/EF,
  RabbitMQ event legs + DLQ/retry queues (delete old queues once
  before restart — inequivalent redeclare), Keycloak/claims, gateway
  routing, scanner/camera/printer hardware, offline till cold-start
  and ingestion, dispatcher HTTP to a real configured endpoint.
  Permission re-seed to catalog 97 + re-login required.
- Decisions still his: e-commerce build-vs-buy; vendor freezes for
  the 7 integration points; M01 masters sign-off (UoM per SKU,
  variants); 17.8 subcontracting confirmation.
- Future phase (not started): home-grown frugal SLM + C# agents —
  chatbot as user assistant while working (in-module, screen/task
  context, permission-scoped), AI search over content/text as a
  separate use case, human approval before any AI change to
  stock/price/payment/finance. No Python.

### Recommended next phase order

1. Live proof + CI (run Slices 1–14 on Babi's machine, fix what
   surfaces, get CI running).
2. Pilot store hardening (one real store end-to-end: masters load,
   till day loop, offline behaviour, hardware).
3. Vendor freezes per integration point, one at a time as the pilot
   needs them (payment and logistics first, typically).
4. SLM agent phase (C# agents; user-assistant chatbot + AI search).
5. E-commerce build-vs-buy decision, then build/buy accordingly.
