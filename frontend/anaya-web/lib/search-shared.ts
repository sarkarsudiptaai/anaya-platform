// Slice 14 (S-E11.20): module registry driving nav + global search.
// One registry: permission-gated entries, keyboard search over screens
// plus entity lookups routed to the owning screen (SKU/barcode →
// catalog/stock, bill → POS return lookup, customer phone → customers,
// order → orders). Cross-entity server search index is future work —
// this never invents results, it routes the query honestly.
export type ModuleEntry = {
  label: string;
  href: string;
  group: string;
  permission?: string;
  keywords: string;
};

export const MODULE_REGISTRY: ModuleEntry[] = [
  { label: 'Home', href: '/app/dashboard/owner', group: 'Home', keywords: 'dashboard owner kpi' },
  { label: 'Sell at POS', href: '/app/pos/sell', group: 'Till', permission: 'pos.sell', keywords: 'bill sale checkout till invoice' },
  { label: 'Handle a return', href: '/app/pos/return', group: 'Till', permission: 'returns.read', keywords: 'return refund exchange credit note' },
  { label: 'Close the day', href: '/app/pos/close-day', group: 'Till', permission: 'pos.day.close', keywords: 'z report cash close variance' },
  { label: 'Customers & loyalty', href: '/app/customers', group: 'Customers', permission: 'customer.read', keywords: 'customer phone loyalty points udhaar coupon' },
  { label: 'Orders, POD & settlement', href: '/app/orders', group: 'Orders & delivery', permission: 'orders.read', keywords: 'order delivery pod cod dispatch rider' },
  { label: 'Procurement & suppliers', href: '/app/procurement', group: 'Stock', permission: 'procurement.read', keywords: 'supplier invoice 3-way match purchase order grn supplier return' },
  { label: 'Receive stock', href: '/app/stock/receive', group: 'Stock', permission: 'procurement.read', keywords: 'grn purchase receive supplier qc' },
  { label: 'Check stock', href: '/app/stock/check', group: 'Stock', permission: 'inventory.read', keywords: 'stock atp balance ledger sku barcode' },
  { label: 'Stock depth', href: '/app/stock/depth', group: 'Stock', permission: 'inventory.read', keywords: 'batch fefo recall replenishment allocation valuation' },
  { label: 'Warehouse', href: '/app/stock/warehouse', group: 'Stock', permission: 'warehouse.read', keywords: 'warehouse location transfer pick putaway dispatch receive' },
  { label: 'Handheld scanning', href: '/app/handheld', group: 'Stock', permission: 'pos.handheld.read', keywords: 'scan handheld count pick label price check' },
  { label: 'Finance books', href: '/app/finance', group: 'Money', permission: 'finance.read', keywords: 'finance day book payable receivable bank gift card' },
  { label: 'GST & ITC', href: '/app/gst', group: 'Money', permission: 'gst.read', keywords: 'gst gstr itc e-invoice e-way tax' },
  { label: 'Catalog', href: '/app/catalog', group: 'Data & Insight', permission: 'catalog.read', keywords: 'catalog sku brand category uom hsn barcode' },
  { label: 'Prices', href: '/app/catalog/prices', group: 'Data & Insight', permission: 'pricing.read', keywords: 'price pricing mrp selling price list rate' },
  { label: 'Planning & forecast', href: '/app/planning', group: 'Data & Insight', permission: 'planning.read', keywords: 'forecast replenishment otb assortment' },
  { label: 'Exceptions & approvals', href: '/app/exceptions', group: 'Data & Insight', permission: 'exceptions.read', keywords: 'exception approval audit anomaly case' },
  { label: 'Business reports', href: '/app/reporting', group: 'Data & Insight', permission: 'reporting.read', keywords: 'report kpi dashboard export schedule' },
  { label: 'Production', href: '/app/production', group: 'Data & Insight', permission: 'production.read', keywords: 'production bom work order mrp subcontract costing' },
  { label: 'Administration & config', href: '/app/admin', group: 'Platform', permission: 'platform.config.read', keywords: 'admin config flags numbering workflow approval template' },
  { label: 'Privacy & DPDP readiness', href: '/app/admin/privacy', group: 'Platform', permission: 'platform.config.read', keywords: 'dpdp privacy consent notice grievance erasure breach retention processor data protection' },
  { label: 'Clients setup', href: '/app/admin/clients', group: 'Platform', permission: 'platform.config.read', keywords: 'clients storefront wpf android handheld enrol device setup version gateway' },
  { label: 'Team & roles', href: '/app/admin/team', group: 'Platform', permission: 'identity.users.manage', keywords: 'team users roles permissions staff invite people access' },
  { label: 'Integration & webhooks', href: '/app/integration', group: 'Platform', permission: 'integration.read', keywords: 'integration webhook adapter import export dlq marketplace payment logistics bank sso' },
  { label: 'Tills & devices', href: '/app/devices', group: 'Platform', permission: 'pos.device.read', keywords: 'device till enrol fleet sync' },
  { label: 'Audit & history', href: '/app/audit', group: 'Platform', permission: 'exceptions.read', keywords: 'audit history who when change log receipts' },
  { label: 'Set up your shop', href: '/app/onboarding', group: 'Platform', keywords: 'onboarding setup invite team checklist' },
];

export function canSeeModule(permissions: string[], entry: ModuleEntry,
  signedIn: boolean): boolean {
  if (!signedIn || !entry.permission) return true;
  if (permissions.includes(entry.permission)) return true;
  return permissions.includes('pos.write')
    && ['pos.sell', 'pos.day.open', 'pos.sync.write'].includes(entry.permission);
}

export function searchModules(query: string, permissions: string[],
  signedIn: boolean): ModuleEntry[] {
  const q = query.trim().toLowerCase();
  const visible = MODULE_REGISTRY.filter((e) => canSeeModule(permissions, e, signedIn));
  if (!q) return visible;
  return visible.filter((e) =>
    e.label.toLowerCase().includes(q)
    || e.keywords.toLowerCase().includes(q)
    || e.group.toLowerCase().includes(q));
}

/**
 * Route an entity-looking query to its owning screen, with the query
 * parameter that screen actually honours: customers reads ?search=
 * (phone-first search), stock/check reads ?q= (name/code/barcode
 * filter). Document prefixes go to the screen that owns the document —
 * never back to /app/search itself. The owning screens do not all
 * pre-fill the document number yet, so the label says where it opens.
 */
export function entityRoute(query: string): { label: string; href: string } | null {
  const q = query.trim();
  if (!q) return null;
  const digits = q.replace(/\D/g, '');
  // Indian mobile: 10 digits, optionally with +91 / 0 prefix. Checked
  // before barcode so a phone never lands in stock.
  if (/^(\+91|91|0)?[6-9]\d{9}$/.test(q.replace(/[\s-]/g, ''))) {
    const phone = digits.slice(-10);
    return {
      label: `Customer by phone ${phone}`,
      href: `/app/customers?search=${encodeURIComponent(phone)}`,
    };
  }
  if (/^\d{8,14}$/.test(q))
    return { label: `Barcode ${q} in stock`, href: `/app/stock/check?q=${encodeURIComponent(q)}` };
  const doc = /^(INV|BILL|RET|PO|ORD)[-/]/i.exec(q);
  if (doc) {
    const prefix = doc[1].toUpperCase();
    const encoded = encodeURIComponent(q);
    if (prefix === 'PO')
      return { label: `Purchase order ${q} in Receive stock`, href: `/app/stock/receive?q=${encoded}` };
    if (prefix === 'ORD')
      return { label: `Order ${q} in Orders & delivery`, href: `/app/orders?q=${encoded}` };
    // INV / BILL / RET: the return screen owns bill lookup.
    return { label: `Bill ${q} in Handle a return`, href: `/app/pos/return?q=${encoded}` };
  }
  return null;
}

/** Recent/favourite screens (UI preference only). */
export function readRecents(): string[] {
  try {
    const raw = window.localStorage.getItem('anaya-recents');
    const parsed = raw ? JSON.parse(raw) as unknown : [];
    return Array.isArray(parsed) ? parsed.filter((x): x is string => typeof x === 'string') : [];
  } catch { return []; }
}

export function recordRecent(href: string): void {
  try {
    const next = [href, ...readRecents().filter((h) => h !== href)].slice(0, 5);
    window.localStorage.setItem('anaya-recents', JSON.stringify(next));
  } catch { /* UI pref only */ }
}

/** Slice B: recents the signed-in user may actually open. A recent
 * recorded under a wider role must not leak a screen name/href after
 * permissions shrink. Demo (not signed in) keeps the full map, matching
 * nav behaviour. */
export function visibleRecents(
  recents: string[], permissions: string[], signedIn: boolean,
): ModuleEntry[] {
  const out: ModuleEntry[] = [];
  for (const href of recents) {
    const entry = MODULE_REGISTRY.find((e) => e.href === href);
    if (entry && canSeeModule(permissions, entry, signedIn)) out.push(entry);
  }
  return out;
}
