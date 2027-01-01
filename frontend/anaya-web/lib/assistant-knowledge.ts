// Guided setup + in-module assistant knowledge (deterministic v1).
// Curated from docs/BUSINESS_FLOW.md and docs/ERP_GAP_SCAN_2026-12-26.md;
// docs/ASSISTANT_KNOWLEDGE.md is the reviewable training pack generated
// from the same content. The assistant GUIDES only: it never writes.
// Any stock/price/payment/finance change is done by the user on the
// owning screen, with human approval where the module requires it.
// SLM swap-in: a C# agent service can replace answerQuery() behind the
// same KnowledgeEntry shape (see docs/ASSISTANT_KNOWLEDGE.md).

export type GuideStep = {
  id: string;
  title: string;
  why: string;
  fields: string[];
  example: string;
  href: string;
  doneWhen: string;
  permission?: string;
};

/** Initial setup, one step at a time — like a person guiding you. */
export const SETUP_STEPS: GuideStep[] = [
  { id: 'business', title: 'Business details', why: 'Legal name, GSTIN and address print on bills and tax papers.', fields: ['Legal business name', 'GSTIN', 'Address, city, state', 'PAN'], example: 'Anaya Living Pvt Ltd · GSTIN 27ABCDE1234F1Z5', href: '/app/onboarding', doneWhen: 'Business details saved on the server.' },
  { id: 'store', title: 'Store & register', why: 'Stock, prices and the till day all belong to a store.', fields: ['Store name/code', 'Register (till)'], example: 'Main Road store · Till 1', href: '/app/admin', doneWhen: 'At least one store exists.', permission: 'platform.config.read' },
  { id: 'uom', title: 'Unit of measure', why: 'A product cannot be created without its base unit.', fields: ['Code', 'Name', 'Conversion factor 1'], example: 'PCS · Pieces · factor 1', href: '/app/catalog/uoms', doneWhen: 'Unit listed in Catalog → Units.', permission: 'catalog.read' },
  { id: 'category', title: 'Category', why: 'Groups products for reports, pricing and the storefront.', fields: ['Category name', 'Parent (optional)'], example: 'Grocery, no parent', href: '/app/catalog/categories', doneWhen: 'Category listed.', permission: 'catalog.read' },
  { id: 'product', title: 'First product', why: 'The item you will buy, price and sell.', fields: ['Code', 'Name', 'Category', 'Unit', 'BUY/SELL'], example: 'AMUL-MILK-500 · Amul Milk 500ml · Grocery · PCS', href: '/app/catalog/skus', doneWhen: 'Product listed in Catalog.', permission: 'catalog.read' },
  { id: 'supplier', title: 'Supplier', why: 'Purchase orders are raised on a supplier.', fields: ['Code', 'Name', 'GSTIN (optional)', 'Payment terms'], example: 'SUP-001 · Amul Distributor · Net 30', href: '/app/stock/receive', doneWhen: 'Supplier appears in the PO dropdown.', permission: 'procurement.read' },
  { id: 'po', title: 'Purchase order', why: 'Records what you ordered, quantity and cost, before goods arrive.', fields: ['Supplier', 'Store', 'Line: product × qty × unit cost', 'Approve + submit'], example: 'Amul Milk 50 × ₹55 = ₹2,750', href: '/app/stock/receive', doneWhen: 'PO under Open purchase orders, total above ₹0.', permission: 'procurement.read' },
  { id: 'grn', title: 'Receive + QC + post', why: 'Only posting a GRN moves stock in. QC Pass/Fail is per line.', fields: ['Received qty', 'Accepted qty', 'Pass/Fail each line', 'Post receipt'], example: 'Received 50 · Accepted 50 · Pass · Post', href: '/app/stock/receive', doneWhen: 'Stock → Check stock shows the quantity. Refreshed mid-QC? Use Receipts waiting → Resume checking.', permission: 'procurement.read' },
  { id: 'price', title: 'Selling price', why: 'POS bills the server price; no price means no sale.', fields: ['Price list (create + activate)', 'Product', 'MRP + selling price'], example: 'Amul Milk MRP ₹66 · selling ₹66', href: '/app/catalog/prices', doneWhen: 'Priced items list shows the product.', permission: 'pricing.read' },
  { id: 'openday', title: 'Open the day', why: 'The till day holds opening cash and every bill of the day.', fields: ['Opening cash', 'Open day'], example: 'Opening cash ₹5,000', href: '/app/pos/sell', doneWhen: 'Till screen shows day OPEN (survives refresh).', permission: 'pos.sell' },
  { id: 'firstsale', title: 'First sale', why: 'Proves catalog → stock → price → bill → stock deduction end to end.', fields: ['Scan/search product', 'Quantity', 'Tender cash/UPI/card', 'Complete'], example: 'Amul Milk × 1 · Cash ₹66', href: '/app/pos/sell', doneWhen: 'Bill number issued; stock drops by the sold qty; dashboard shows live sales.', permission: 'pos.sell' },
];

export type KnowledgeEntry = {
  id: string;
  question: string;
  keywords: string;
  module: string;
  href: string;
  permission?: string;
  steps: string[];
  caution?: string;
};

export const KNOWLEDGE: KnowledgeEntry[] = [
  { id: 'setup', question: 'How do I set up the shop initially?', keywords: 'setup initial start new shop onboarding first begin', module: 'Setup', href: '/app/onboarding', steps: ['Open Set up your shop — the guided wizard shows one step at a time.', 'Business details → store → unit → category → product.', 'Supplier → purchase order → receive/QC/post → price.', 'Open the day and make the first sale. Progress is saved on the server; resume any time.'] },
  { id: 'receive', question: 'How do I receive stock?', keywords: 'receive stock grn goods inward supplier delivery qc post', module: 'Stock', href: '/app/stock/receive', permission: 'procurement.read', steps: ['Stock → Receive stock.', 'Create supplier if needed, then purchase order (qty × unit cost) → Approve + submit.', 'Click the open PO → enter received/accepted → Save receipt.', 'Pass or Fail every line, then Post receipt — only posting moves stock in.'], caution: 'Refreshed mid-QC? Receipts waiting for checking → Resume checking. Nothing is lost.' },
  { id: 'cancel-po', question: 'How do I cancel a wrong purchase order?', keywords: 'cancel delete wrong purchase order po zero amount', module: 'Stock', href: '/app/stock/receive', permission: 'procurement.read', steps: ['Stock → Receive stock, find the PO in draft or open list.', 'Cancel PO → confirm. It becomes CANCELLED, never hard-deleted (audit).'], caution: 'Cancel is blocked once goods are received or a receipt is waiting.' },
  { id: 'sell', question: 'How do I sell at POS?', keywords: 'sell sale bill pos till checkout tender cash upi card', module: 'Till', href: '/app/pos/sell', permission: 'pos.sell', steps: ['Open the day with opening cash if not open.', 'Scan or search the product, set quantity.', 'Choose tender (cash/UPI/card, split allowed) → Complete.', 'Bill number is issued and stock deducts automatically.'], caution: 'Server is price/tax authority — the till preview never bills a different price.' },
  { id: 'return', question: 'How do I handle a return?', keywords: 'return refund exchange credit note bill back', module: 'Till', href: '/app/pos/return', permission: 'returns.read', steps: ['POS → Handle a return → find the bill by invoice number.', 'Receive the items, inspect, choose outcome: restock / refund / exchange / dispose.', 'Close the return; refund follows the stored returned value.'], caution: 'Refreshed mid-return? Returns waiting → Resume return.' },
  { id: 'close', question: 'How do I close the day?', keywords: 'close day z report cash count variance blind', module: 'Till', href: '/app/pos/close-day', permission: 'pos.day.close', steps: ['POS → Close the day.', 'Count the cash blind (expected cash is computed by the service, never typed).', 'Close — variance between expected and counted is shown.'] },
  { id: 'price', question: 'How do I set or change a price?', keywords: 'price mrp selling rate price list change discount promotion', module: 'Catalog', href: '/app/catalog/prices', permission: 'pricing.read', steps: ['Catalog → Prices → create + activate a price list if none.', 'Pick the product, set MRP and selling price, save.', 'POS and storefront bill the new server price from then on.'], caution: 'Price changes are a human decision — the assistant never changes prices.' },
  { id: 'stock', question: 'How do I check stock?', keywords: 'check stock balance atp available quantity ledger low', module: 'Stock', href: '/app/stock/check', permission: 'inventory.read', steps: ['Stock → Check stock, search by name/code/barcode.', 'ATP = physical − reserved − allocated − quarantine; in-transit is never ATP.', 'Ledger shows every movement; it is append-only.'] },
  { id: 'product', question: 'How do I add a product?', keywords: 'add product sku item catalog barcode hsn variant', module: 'Catalog', href: '/app/catalog/skus', permission: 'catalog.read', steps: ['First create the unit (Catalog → Units) and category if missing.', 'Catalog → Products → code, name, category, unit, BUY/SELL.', 'Add barcode/HSN/variants from the product editors; then set its price.'] },
  { id: 'orders', question: 'How do orders and delivery work?', keywords: 'order delivery dispatch rider pod cod settlement rto', module: 'Orders', href: '/app/orders', permission: 'orders.read', steps: ['Orders → open the order → confirm, pick/pack, dispatch.', 'Rider delivers: POD on success, fail/RTO on refusal, COD collected.', 'Settlement approves and records the cash pickup.'] },
  { id: 'customer', question: 'How do customers and loyalty work?', keywords: 'customer phone loyalty points udhaar coupon merge', module: 'Customers', href: '/app/customers', permission: 'customer.read', steps: ['Customer identity is phone-first — search by mobile number.', 'Points earn/redeem atomically, never below zero; udhaar tracks credit.', 'Duplicate numbers can be merged from the customer screen.'] },
  { id: 'team', question: 'How do I add team and roles?', keywords: 'team user role permission staff access invite people', module: 'Platform', href: '/app/admin/team', permission: 'identity.users.manage', steps: ['Administration → Team & roles.', 'Add the person, assign a role; permissions follow the role.', 'A person can never approve their own void.'] },
  { id: 'dpdp', question: 'How do I handle privacy, consent and DPDP requests?', keywords: 'dpdp privacy consent notice grievance erasure export breach retention processor data protection rights', module: 'Platform', href: '/app/admin/privacy', permission: 'platform.config.read', steps: ['Administration → Privacy & DPDP readiness: set fiduciary, grievance contact, notice version/text, purposes and retention.', 'Register every rights/grievance request — due date is tracked, overdue is flagged.', 'Record breaches and stamp Board/principal notification; keep the processor register with contract references.', 'Per-customer consent, privacy export and erasure are on Customers & loyalty.'], caution: 'Tooling only — not legal advice or certification; the shop owns its notice and decisions.' },
  { id: 'device', question: 'How do I enrol a till or handheld?', keywords: 'device till handheld enrol enroll scanner fleet sync', module: 'Platform', href: '/app/devices', permission: 'pos.device.read', steps: ['Tills & devices → create the device for its store/till.', 'Use the one-time enrolment code on the device.', 'Master data syncs server → store → device; offline bills queue and sync.'] },
  { id: 'clients', question: 'How do I set up the storefront, WPF till or Android app?', keywords: 'storefront clients setup wpf android handheld enrol env config gateway version', module: 'Platform', href: '/app/admin/clients', permission: 'platform.config.read', steps: ['Administration → Clients setup: pick the store, switch Storefront enabled on, Save, then Test connection.', 'Set WPF/Android minimum versions if needed.', 'Enrol each till/handheld there and copy its one-time code into the app. No file editing.'] },
  { id: 'signout', question: 'How do I sign out?', keywords: 'sign out logout sign in login session', module: 'Platform', href: '/app/onboarding', steps: ['Sign out button in the top bar ends the SSO session.', 'Sign-in always shows the form — no silent auto-login.'] },
  { id: 'finance', question: 'How does finance work?', keywords: 'finance payable receivable ageing bank accounting export import', module: 'Money', href: '/app/finance', permission: 'finance.read', steps: ['Finance is simple/traditional — day book, payables, receivables, ageing.', 'Accounting data moves by import/export to your accountant system.', 'Posted entries are immutable; correction is a reversal entry.'] },
  { id: 'gst', question: 'How does GST work?', keywords: 'gst gstr itc tax filing e-invoice e-way', module: 'Money', href: '/app/gst', permission: 'gst.read', steps: ['GST screen shows filings, ITC and the invoice register.', 'Filed GST is immutable; ITC moves CLAIMED → REVERSED only.', 'E-invoice/e-way activate when a vendor is configured (placeholder until then).'] },
  { id: 'planning', question: 'How does replenishment planning work?', keywords: 'planning forecast replenishment reorder otb assortment propose', module: 'Planning', href: '/app/planning', permission: 'planning.read', steps: ['Planning proposes replenishment deterministically from stock and sales.', 'Approve or reject proposals; approved ones can draft a PO (human approves the PO).', 'No model invents numbers — formulas are named and explainable.'] },
  { id: 'exceptions', question: 'What are exceptions and approvals?', keywords: 'exception approval anomaly case maker checker audit', module: 'Exceptions', href: '/app/exceptions', permission: 'exceptions.read', steps: ['Exceptions are cases needing a human decision (variance, anomaly, approval).', 'Maker-checker: the approver is never the maker.', 'Every decision is audited with who/when.'] },
  { id: 'production', question: 'How does production work?', keywords: 'production bom work order mrp wip subcontract manufacturing', module: 'Production', href: '/app/production', permission: 'production.read', steps: ['Define BOM and work centres, raise a work order.', 'Issue material, record WIP, receive finished goods into stock.'] },
  { id: 'integration', question: 'How do integrations and import work?', keywords: 'integration webhook import export adapter payment marketplace logistics bank sso', module: 'Platform', href: '/app/integration', permission: 'integration.read', steps: ['Import masters (SKU/price/customer/opening stock) — dry-run first, then apply.', 'Webhooks are signed with DLQ/replay; external adapters answer NOT_CONFIGURED until a vendor is frozen.', 'No vendor functionality is invented.'] },
  { id: 'reports', question: 'Where are reports and KPIs?', keywords: 'report kpi dashboard analytics export schedule builder', module: 'Reports', href: '/app/reporting', permission: 'reporting.read', steps: ['Business reports: named KPIs, dashboard builder, rollups, schedules.', 'Owner dashboard shows live sales/bills; ₹0 on a fresh shop is live, not demo.'] },
  { id: 'warehouse', question: 'How does the warehouse work?', keywords: 'warehouse bin putaway pick transfer location dispatch', module: 'Stock', href: '/app/stock/warehouse', permission: 'warehouse.read', steps: ['Bins hold stock by location; putaway and pick move it with scan confirmation.', 'Transfers move stock store-to-store with in-transit never counted as ATP.'] },
  { id: 'handheld', question: 'How does handheld scanning work?', keywords: 'handheld scan count price check label pick deduct', module: 'Stock', href: '/app/handheld', permission: 'pos.handheld.read', steps: ['Handheld tasks: price check, count, pick, label, scan-register.', 'Scan-register deducts from the store atomically; stock never goes negative.', 'RECEIVE never scan-deducts — deduction is its own labelled command.'] },
];

export type AssistantAnswer = {
  entry: KnowledgeEntry | null;
  text: string;
};

function tokens(s: string): string[] {
  return s.toLowerCase().replace(/[^a-z0-9 ]/g, ' ').split(/\s+/).filter((w) => w.length > 2);
}

/** Deterministic v1 answering: keyword scoring over the curated pack.
 *  Permission-scoped: entries the user cannot open are not suggested. */
export function answerQuery(
  query: string,
  permissions: string[] = [],
  signedIn = true,
): AssistantAnswer {
  const q = tokens(query);
  let best: KnowledgeEntry | null = null;
  let bestScore = 0;
  for (const entry of KNOWLEDGE) {
    if (signedIn && entry.permission && permissions.length > 0
      && !permissions.includes(entry.permission)
      && !(permissions.includes('pos.write') && entry.permission === 'pos.sell')) continue;
    const hay = new Set([...tokens(entry.question), ...tokens(entry.keywords), ...tokens(entry.module)]);
    let score = 0;
    for (const w of q) if (hay.has(w)) score += 1;
    if (score > bestScore) { bestScore = score; best = entry; }
  }
  if (!best || bestScore === 0) {
    return { entry: null, text: 'I can guide setup, receive, sell, return, close day, price, stock, orders, customers, team, devices, finance, GST, planning and more. Ask like: "how do I receive stock?" I guide step by step and never change stock, price, payment or finance myself.' };
  }
  return { entry: best, text: best.question };
}

/** Contextual help for the screen the user is on. */
export function contextForPath(pathname: string): KnowledgeEntry | null {
  const map: [string, string][] = [
    ['/app/onboarding', 'setup'], ['/app/stock/receive', 'receive'],
    ['/app/stock/check', 'stock'], ['/app/stock/warehouse', 'warehouse'],
    ['/app/pos/sell', 'sell'], ['/app/pos/return', 'return'],
    ['/app/pos/close-day', 'close'], ['/app/catalog/prices', 'price'],
    ['/app/catalog', 'product'], ['/app/orders', 'orders'],
    ['/app/customers', 'customer'], ['/app/admin/team', 'team'],
    ['/app/devices', 'device'], ['/app/finance', 'finance'],
    ['/app/gst', 'gst'], ['/app/planning', 'planning'],
    ['/app/exceptions', 'exceptions'], ['/app/production', 'production'],
    ['/app/integration', 'integration'], ['/app/reporting', 'reports'],
    ['/app/handheld', 'handheld'], ['/app/procurement', 'receive'],
  ];
  for (const [prefix, id] of map) {
    if (pathname.startsWith(prefix)) return KNOWLEDGE.find((e) => e.id === id) ?? null;
  }
  return KNOWLEDGE.find((e) => e.id === 'setup') ?? null;
}

/** Concise display: at most 3 short steps, never repeated blocks. */
export function conciseSteps(steps: string[]): string[] {
  return [...new Set(steps)].slice(0, 3);
}
