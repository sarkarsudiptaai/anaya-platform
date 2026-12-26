# Anaya — one business flow, end to end

The core day loop. Every step is resumable after a browser refresh:
state lives in the backend, not the page. Errors are shown as the API
returns them; demo figures never mask a live failure.

| # | Step | Click path | Done when |
|---|------|-----------|-----------|
| 1 | Unit | Catalog → Units → create `PCS` Pieces, factor 1 | Unit listed |
| 2 | Category | Catalog → Categories → create `Grocery` | Category listed |
| 3 | Product | Catalog → Products → code, name, category, unit, BUY | Product listed |
| 4 | Supplier | Stock → Receive stock → 1·Supplier (code, name, GSTIN, Net 30) | Supplier in PO dropdown |
| 5 | Purchase order | 2·Purchase order → supplier, store, line qty × unit cost → Create → Approve + submit | PO under Open purchase orders, total > ₹0 |
| 5a | Cancel a wrong PO | Cancel PO button (draft or open list) → confirm | PO CANCELLED (never hard-deleted; blocked once received or a receipt is waiting) |
| 6 | Receive + QC | Click open PO → received/accepted counts → Save receipt → **Pass/Fail each line** → Post receipt | Stock up; if you refresh mid-QC, use **Receipts waiting for checking → Resume checking** |
| 7 | Price | Catalog → Prices → create + activate list → set MRP + selling price | Priced items list shows the product |
| 8 | Open day | POS → Sell → opening cash ₹5,000 → Open day | Till screen, day OPEN (survives refresh) |
| 9 | Sell | Scan/search product → qty → tender (cash/UPI/card) → Complete | Bill number; stock deducts |
| 10 | Return | POS → Return → find bill by invoice number → receive → inspect → outcome (restock/refund/exchange/dispose) → close | If you refresh mid-return, use **Returns waiting → Resume return** |
| 11 | Close day | POS → Close day → count cash (blind) → Close | Expected vs counted variance shown |
| 12 | Stock check | Stock → Check stock | Balance/ATP matches sales + returns |
| 13 | Dashboard | Owner dashboard | Live sales/bills (₹0 on a fresh shop is live, not demo) |


## New screens (Slices B/C, 2026-12-26)

| Screen | Click path | What it does |
|---|---|---|
| Procurement & suppliers | Procurement (`/app/procurement`) | Supplier invoices + 3-way match, supplier returns, PO/GRN history, suppliers |
| Operations panels | Stock → Depth / Warehouse; POS → Sell; Orders; Customers; Finance; GST; Planning; Reporting | Permission-gated live sections per module (cycle counts, reservations, batches/serials, bins, putaway/pick, held bills, X/Z + shifts, fulfilment, ageing/merge/segments/coupons, statement match/dunning, ITC/e-doc queues, plans/forecasts, dashboard builder/rollups/schedules). Forms keep a device-local draft after refresh; server stays authority |
| Admin masters / Audit / Handheld / Onboarding | Admin, Audit, Handheld, Onboarding | Stores/registers/regions/organisation/approval limits, audit search/replay, handheld tasks, business-details persistence |
| Swagger (API) | http://localhost:5000/swagger | Aggregated OpenAPI for all 17 services + Gateway, Development only; direct service `/swagger` for Try-it-out; see docs/SWAGGER.md |

## Rules that keep the flow honest

- GRN line QC values are `PENDING/PASS/FAIL`; GRN status is
  `DRAFT → QC_PENDING → POSTED`. Post is refused until every line is decided.
- Only posting a GRN moves stock in; only a completed sale moves it out;
  returns move it per outcome. Ledger is append-only.
- Server is price/tax authority at POS; the till preview never bills.
- A person cannot approve their own void; expected cash at close is
  computed by the service, never typed.
- Sign out (top bar) ends the Keycloak SSO session; sign-in always
  shows the form (no silent auto-login).

## Known gaps (honest)

- Held/draft sale cart is till-local until held server-side; recall exists.
- Prices screen shows the first/active list's items.
- Weekly/monthly rollups are in the Reporting operations panel.
- Barcode/variant SKU picker loads first 100 SKUs; shift close needs the shift ID from the till session; legacy screen-body Hindi strings pending (shell/nav translated).
