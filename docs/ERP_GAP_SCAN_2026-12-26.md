# Anaya ERP gap scan — 2026-12-26

Direction (Babi): scan entire ERP, one business flow running smoothly, no restart/dead ends.
Method: every frontend module vs backend controllers/constants — missing create/edit/cancel/resume,
status-spelling mismatches, client-only state lost on refresh, dead-end statuses, demo masking
live errors, permission gating, nav/search discoverability. External integrations NOT_CONFIGURED
are placeholders by vendor freeze, not gaps. Finance simple/traditional + import/export.

Counts: Critical 10, High ~38, Medium ~35, Low ~8. Critical+High fixed in this pass
(frontend; no backend change). Medium/Low backlog below with reasons.
Verification: tsc strict clean, vitest 225/225 (29 files), eslint clean, next build green.
Not live-tested on Babi's machine — first run there is proof.

## Critical — fixed

| Module | Gap | Fix |
|---|---|---|
| Identity/Team | No Team & roles screen at all | /app/admin/team: users CRUD/deactivate/roles, roles + permission editor, registry entry |
| Devices | Fleet read-only, no create/revoke/reissue | Device admin panel, one-time enrolment code shown once |
| Devices/POS sync | pack/ routes 404 vs backend sync/ | ingestion-api sync/ + shape mapping |
| Auth | Refresh cookie bounce to login, rotation-reuse race, no Identity logout, wrong landing | Proxy refresh, single-flight, POST sign-out revoking refresh, landingPath, OAuth state |
| Orders | Read-only list, lifecycle dead-end | Detail + status-gated lifecycle, create, lines |
| Orders/Delivery | No rider/POD/fail/RTO/COD actions | Delivery manage panel per status; settlement approve, pickup confirm |
| Planning | Replenishment PENDING dead-end, recompute wedged | Suggestions list approve/reject/mark-ordered |
| Exceptions | Cases read-only, stuck OPEN | Assign/investigate/resolve/close + notes |
| Production | No work-order/BOM lifecycle UI | Work orders + lifecycle, BOM, work centres |
| Procurement | PARTIALLY_RECEIVED PO unreceivable | Open POs include partial; receive both |

## High — fixed (summary by module)

- Catalog/Pricing: broken SKU Delete removed, reactivate, demo only on unreachable, canWrite gating.
- Stock/POS/Returns: demo masking removed (receive/check/close-day), return outcome resume + history,
  draft-sale resume, remove/mark-failed tender, POINTS/COUPON in close mix, supplier edit/deactivate,
  GRN reject, PO close, Warehouse screen, inventory adjustment + quarantine release.
- Customer: edit/activate/deactivate, addresses, loyalty enrol/adjust/history, campaign status gating.
- Finance: Execute gated finance.payment.approve; payables/receivables lists, proposal picker (no GUID).
- GST: per-filing ARN gated gst.file, filing export, invoice register, registration picker.
- Planning/Exceptions: OTB release, real propose inputs (no fabricated payload), rule edit prefill
  (no silent reset), permission gating.
- Dashboard/Reporting: per-card live/demo by kind, demo only unreachable, live copy cleaned,
  schedule/KPI real inputs + gating.
- Production/Integration/Admin: real inputs (no fabricated values), webhook/system
  edit/activate/deactivate/delete, delivery status filter + pagination, per-section errors,
  Admin forms prefilled (calendar/HSN/stock-policy no longer reset).
- Search: entity routes fixed, permission-filtered results. Handheld/search params honoured.

## Backlog — Medium/Low (deferred, reasons)

- Stores/registers/regions/organisation/approval-limits UI (High, next pass — Team landed first).
- Onboarding business-details persistence + checklist server state.
- Admin: data scopes, platform audit, approval delegate/cancel, numbering gaps.
- Catalog: HSN/tax-slab/barcode/variant editors, PLU preserve, pagination beyond 100.
- Pricing: promotions/discount rules/price-change approvals, list archive, effective/history.
- Handheld: device identity from IndexedDB, create/cancel task, label-from-scan, draft persistence.
- Audit: event list/search, platform/POS logs, replay button.
- Procurement: supplier invoices/3-way match/supplier returns, PO/GRN history, pagination caps.
- Inventory/Warehouse: cycle count, reservations/allocations, batch recall, putaway/pick lifecycle.
- POS: X/Z reports, receipt reprint, bill discount/promotion, shift float/handover, permission props.
- Orders: fulfilment pick/pack UI, channel/B2B/credit masters, settlement/pickup create, invoice/tracking.
- Customer: ageing view, merge picker, segment members, PERCENT coupons.
- Finance/GST: statement manual match, dunning, ITC eligibility both ways, e-doc status gating.
- Planning/Reporting: plans/forecasts/assortments UI, dashboard builder, schedule deactivate (backend).
- Backend additive: OTB commitments list endpoint; webhook-deliveries validator RETRYING/DEAD_LETTER;
  user reactivate; return cancel; handheld task release; SKU lifecycleStatus in response.
- Cross-cutting: form-draft persistence, list pagination/search everywhere, recents permission filter.

## Babi test steps

git pull, restart frontend, then: sign out/in (form shows, lands by role) → Team & roles →
Devices create (enrolment code) → Receive partial PO → Orders detail lifecycle →
Planning suggestion approve → Exceptions case resolve → Production work order lifecycle.
Full day loop: docs/BUSINESS_FLOW.md.
