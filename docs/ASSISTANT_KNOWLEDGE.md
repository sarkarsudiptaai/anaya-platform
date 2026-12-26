# Anaya assistant knowledge pack

Reviewable training data for the in-module assistant. Generated from lib/assistant-knowledge.ts, curated from docs/BUSINESS_FLOW.md and docs/ERP_GAP_SCAN_2026-12-26.md. Edit the TypeScript source, regenerate this file; never edit answers only here.

## Rules

- Assistant guides step by step; it never writes. Stock, price, payment and finance changes are made by the user on the owning screen, with human approval where the module requires it (maker-checker, approver != actor).
- Live facts (open POs, receipts waiting, stock, sales today) come from existing Gateway APIs, permission-scoped; unreadable sections are omitted, never demo-filled.
- Unknown questions get a scope answer, never invented steps or vendor functionality. External integrations answer NOT_CONFIGURED until a vendor is frozen.

## Architecture: deterministic v1 -> C# SLM agent

- v1 (now): curated KnowledgeEntry pack + keyword scoring in the frontend; contextual help per route; live summary via server action.
- Knowledge ingestion pipeline: repo docs (BUSINESS_FLOW, gap scan, module docs) + this pack -> structured Q->steps entries (reviewed in git) -> index. Tenant data is NOT trained into the model; it is fetched live per query, permission-scoped, so answers are current and tenant-isolated.
- SLM swap-in: a small C# agent service (CPU, frugal, home-grown SLM; no Python) exposes POST /assistant/ask {query, route, permissions} -> {entryId, steps, href, liveFacts}. It retrieves from the same index, phrases the answer, and must cite entryId; write actions remain human-confirmed deep links, never agent-executed.
- Anomaly/recommendation/orchestration agents reuse the same boundary: read live facts, propose, human approves.

## Guided setup steps

### Business details
- Why: Legal name, GSTIN and address print on bills and tax papers.
- Fields: Legal business name; GSTIN; Address, city, state; PAN
- Example: Anaya Living Pvt Ltd · GSTIN 27ABCDE1234F1Z5
- Screen: /app/onboarding
- Done when: Business details saved on the server.

### Store & register
- Why: Stock, prices and the till day all belong to a store.
- Fields: Store name/code; Register (till)
- Example: Main Road store · Till 1
- Screen: /app/admin
- Done when: At least one store exists.

### Unit of measure
- Why: A product cannot be created without its base unit.
- Fields: Code; Name; Conversion factor 1
- Example: PCS · Pieces · factor 1
- Screen: /app/catalog/uoms
- Done when: Unit listed in Catalog → Units.

### Category
- Why: Groups products for reports, pricing and the storefront.
- Fields: Category name; Parent (optional)
- Example: Grocery, no parent
- Screen: /app/catalog/categories
- Done when: Category listed.

### First product
- Why: The item you will buy, price and sell.
- Fields: Code; Name; Category; Unit; BUY/SELL
- Example: AMUL-MILK-500 · Amul Milk 500ml · Grocery · PCS
- Screen: /app/catalog/skus
- Done when: Product listed in Catalog.

### Supplier
- Why: Purchase orders are raised on a supplier.
- Fields: Code; Name; GSTIN (optional); Payment terms
- Example: SUP-001 · Amul Distributor · Net 30
- Screen: /app/stock/receive
- Done when: Supplier appears in the PO dropdown.

### Purchase order
- Why: Records what you ordered, quantity and cost, before goods arrive.
- Fields: Supplier; Store; Line: product × qty × unit cost; Approve + submit
- Example: Amul Milk 50 × ₹55 = ₹2,750
- Screen: /app/stock/receive
- Done when: PO under Open purchase orders, total above ₹0.

### Receive + QC + post
- Why: Only posting a GRN moves stock in. QC Pass/Fail is per line.
- Fields: Received qty; Accepted qty; Pass/Fail each line; Post receipt
- Example: Received 50 · Accepted 50 · Pass · Post
- Screen: /app/stock/receive
- Done when: Stock → Check stock shows the quantity. Refreshed mid-QC? Use Receipts waiting → Resume checking.

### Selling price
- Why: POS bills the server price; no price means no sale.
- Fields: Price list (create + activate); Product; MRP + selling price
- Example: Amul Milk MRP ₹66 · selling ₹66
- Screen: /app/catalog/prices
- Done when: Priced items list shows the product.

### Open the day
- Why: The till day holds opening cash and every bill of the day.
- Fields: Opening cash; Open day
- Example: Opening cash ₹5,000
- Screen: /app/pos/sell
- Done when: Till screen shows day OPEN (survives refresh).

### First sale
- Why: Proves catalog → stock → price → bill → stock deduction end to end.
- Fields: Scan/search product; Quantity; Tender cash/UPI/card; Complete
- Example: Amul Milk × 1 · Cash ₹66
- Screen: /app/pos/sell
- Done when: Bill number issued; stock drops by the sold qty; dashboard shows live sales.

## Questions -> steps

### How do I set up the shop initially?
- Module: Setup · Screen: /app/onboarding
- Keywords: setup initial start new shop onboarding first begin
1. Open Set up your shop — the guided wizard shows one step at a time.
2. Business details → store → unit → category → product.
3. Supplier → purchase order → receive/QC/post → price.
4. Open the day and make the first sale. Progress is saved on the server; resume any time.

### How do I receive stock?
- Module: Stock · Screen: /app/stock/receive · Permission: procurement.read
- Keywords: receive stock grn goods inward supplier delivery qc post
1. Stock → Receive stock.
2. Create supplier if needed, then purchase order (qty × unit cost) → Approve + submit.
3. Click the open PO → enter received/accepted → Save receipt.
4. Pass or Fail every line, then Post receipt — only posting moves stock in.
- Caution: Refreshed mid-QC? Receipts waiting for checking → Resume checking. Nothing is lost.

### How do I cancel a wrong purchase order?
- Module: Stock · Screen: /app/stock/receive · Permission: procurement.read
- Keywords: cancel delete wrong purchase order po zero amount
1. Stock → Receive stock, find the PO in draft or open list.
2. Cancel PO → confirm. It becomes CANCELLED, never hard-deleted (audit).
- Caution: Cancel is blocked once goods are received or a receipt is waiting.

### How do I sell at POS?
- Module: Till · Screen: /app/pos/sell · Permission: pos.sell
- Keywords: sell sale bill pos till checkout tender cash upi card
1. Open the day with opening cash if not open.
2. Scan or search the product, set quantity.
3. Choose tender (cash/UPI/card, split allowed) → Complete.
4. Bill number is issued and stock deducts automatically.
- Caution: Server is price/tax authority — the till preview never bills a different price.

### How do I handle a return?
- Module: Till · Screen: /app/pos/return · Permission: returns.read
- Keywords: return refund exchange credit note bill back
1. POS → Handle a return → find the bill by invoice number.
2. Receive the items, inspect, choose outcome: restock / refund / exchange / dispose.
3. Close the return; refund follows the stored returned value.
- Caution: Refreshed mid-return? Returns waiting → Resume return.

### How do I close the day?
- Module: Till · Screen: /app/pos/close-day · Permission: pos.day.close
- Keywords: close day z report cash count variance blind
1. POS → Close the day.
2. Count the cash blind (expected cash is computed by the service, never typed).
3. Close — variance between expected and counted is shown.

### How do I set or change a price?
- Module: Catalog · Screen: /app/catalog/prices · Permission: pricing.read
- Keywords: price mrp selling rate price list change discount promotion
1. Catalog → Prices → create + activate a price list if none.
2. Pick the product, set MRP and selling price, save.
3. POS and storefront bill the new server price from then on.
- Caution: Price changes are a human decision — the assistant never changes prices.

### How do I check stock?
- Module: Stock · Screen: /app/stock/check · Permission: inventory.read
- Keywords: check stock balance atp available quantity ledger low
1. Stock → Check stock, search by name/code/barcode.
2. ATP = physical − reserved − allocated − quarantine; in-transit is never ATP.
3. Ledger shows every movement; it is append-only.

### How do I add a product?
- Module: Catalog · Screen: /app/catalog/skus · Permission: catalog.read
- Keywords: add product sku item catalog barcode hsn variant
1. First create the unit (Catalog → Units) and category if missing.
2. Catalog → Products → code, name, category, unit, BUY/SELL.
3. Add barcode/HSN/variants from the product editors; then set its price.

### How do orders and delivery work?
- Module: Orders · Screen: /app/orders · Permission: orders.read
- Keywords: order delivery dispatch rider pod cod settlement rto
1. Orders → open the order → confirm, pick/pack, dispatch.
2. Rider delivers: POD on success, fail/RTO on refusal, COD collected.
3. Settlement approves and records the cash pickup.

### How do customers and loyalty work?
- Module: Customers · Screen: /app/customers · Permission: customer.read
- Keywords: customer phone loyalty points udhaar coupon merge
1. Customer identity is phone-first — search by mobile number.
2. Points earn/redeem atomically, never below zero; udhaar tracks credit.
3. Duplicate numbers can be merged from the customer screen.

### How do I add team and roles?
- Module: Platform · Screen: /app/admin/team · Permission: identity.users.manage
- Keywords: team user role permission staff access invite people
1. Administration → Team & roles.
2. Add the person, assign a role; permissions follow the role.
3. A person can never approve their own void.

### How do I enrol a till or handheld?
- Module: Platform · Screen: /app/devices · Permission: pos.device.read
- Keywords: device till handheld enrol enroll scanner fleet sync
1. Tills & devices → create the device for its store/till.
2. Use the one-time enrolment code on the device.
3. Master data syncs server → store → device; offline bills queue and sync.

### How do I sign out?
- Module: Platform · Screen: /app/onboarding
- Keywords: sign out logout sign in login session
1. Sign out button in the top bar ends the SSO session.
2. Sign-in always shows the form — no silent auto-login.

### How does finance work?
- Module: Money · Screen: /app/finance · Permission: finance.read
- Keywords: finance payable receivable ageing bank accounting export import
1. Finance is simple/traditional — day book, payables, receivables, ageing.
2. Accounting data moves by import/export to your accountant system.
3. Posted entries are immutable; correction is a reversal entry.

### How does GST work?
- Module: Money · Screen: /app/gst · Permission: gst.read
- Keywords: gst gstr itc tax filing e-invoice e-way
1. GST screen shows filings, ITC and the invoice register.
2. Filed GST is immutable; ITC moves CLAIMED → REVERSED only.
3. E-invoice/e-way activate when a vendor is configured (placeholder until then).

### How does replenishment planning work?
- Module: Planning · Screen: /app/planning · Permission: planning.read
- Keywords: planning forecast replenishment reorder otb assortment propose
1. Planning proposes replenishment deterministically from stock and sales.
2. Approve or reject proposals; approved ones can draft a PO (human approves the PO).
3. No model invents numbers — formulas are named and explainable.

### What are exceptions and approvals?
- Module: Exceptions · Screen: /app/exceptions · Permission: exceptions.read
- Keywords: exception approval anomaly case maker checker audit
1. Exceptions are cases needing a human decision (variance, anomaly, approval).
2. Maker-checker: the approver is never the maker.
3. Every decision is audited with who/when.

### How does production work?
- Module: Production · Screen: /app/production · Permission: production.read
- Keywords: production bom work order mrp wip subcontract manufacturing
1. Define BOM and work centres, raise a work order.
2. Issue material, record WIP, receive finished goods into stock.

### How do integrations and import work?
- Module: Platform · Screen: /app/integration · Permission: integration.read
- Keywords: integration webhook import export adapter payment marketplace logistics bank sso
1. Import masters (SKU/price/customer/opening stock) — dry-run first, then apply.
2. Webhooks are signed with DLQ/replay; external adapters answer NOT_CONFIGURED until a vendor is frozen.
3. No vendor functionality is invented.

### Where are reports and KPIs?
- Module: Reports · Screen: /app/reporting · Permission: reporting.read
- Keywords: report kpi dashboard analytics export schedule builder
1. Business reports: named KPIs, dashboard builder, rollups, schedules.
2. Owner dashboard shows live sales/bills; ₹0 on a fresh shop is live, not demo.

### How does the warehouse work?
- Module: Stock · Screen: /app/stock/warehouse · Permission: warehouse.read
- Keywords: warehouse bin putaway pick transfer location dispatch
1. Bins hold stock by location; putaway and pick move it with scan confirmation.
2. Transfers move stock store-to-store with in-transit never counted as ATP.

### How does handheld scanning work?
- Module: Stock · Screen: /app/handheld · Permission: pos.handheld.read
- Keywords: handheld scan count price check label pick deduct
1. Handheld tasks: price check, count, pick, label, scan-register.
2. Scan-register deducts from the store atomically; stock never goes negative.
3. RECEIVE never scan-deducts — deduction is its own labelled command.

