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
  { label: 'Receive stock', href: '/app/stock/receive', group: 'Stock', permission: 'procurement.read', keywords: 'grn purchase receive supplier qc' },
  { label: 'Check stock', href: '/app/stock/check', group: 'Stock', permission: 'inventory.read', keywords: 'stock atp balance ledger sku barcode' },
  { label: 'Stock depth', href: '/app/stock/depth', group: 'Stock', permission: 'inventory.read', keywords: 'batch fefo recall replenishment allocation valuation' },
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

/** Route an entity-looking query to its owning screen. */
export function entityRoute(query: string): { label: string; href: string } | null {
  const q = query.trim();
  if (!q) return null;
  if (/^\d{10}$/.test(q.replace(/\D/g, '')) && q.replace(/\D/g, '').length === 10)
    return { label: `Customer by phone ${q}`, href: `/app/customers?phone=${encodeURIComponent(q)}` };
  if (/^\d{8,14}$/.test(q))
    return { label: `Barcode ${q} in catalog/stock`, href: `/app/stock/check?q=${encodeURIComponent(q)}` };
  if (/^(INV|BILL|RET|PO|ORD)[-/]/i.test(q))
    return { label: `Document ${q}`, href: `/app/search?q=${encodeURIComponent(q)}` };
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
