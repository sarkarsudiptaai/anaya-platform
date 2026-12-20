// Master pack on the device (Slice 5, S-E4.1/S-E4.4): the Slice 4
// snapshot/delta stored in IndexedDB and used for offline selling —
// catalogue, price, HSN tax and assortment tombstones as the server
// published them (server wins for masters). The till sells from this
// pack, not from a seen-products cache; pack version + age are shown
// and bounded-authority policy warns/blocks on staleness.
//
// Client-safe pure logic + KvStore persistence. Payload shapes mirror
// MasterPropagationHandler (POS) exactly.

import { metaStore, packStore, type KvStore } from './idb';

export type MasterPackEntry = {
  packVersion: number;
  scopeKey: string;
  entityType: string;
  entityId: string;
  skuId: string | null;
  operation: string; // UPSERT | DELETE | BLOCK
  payload: string; // JSON snapshot
  isSellable: boolean;
  isForced: boolean;
  effectiveFrom: string | null;
};

export type PackMeta = {
  deviceId: string;
  storeId: string;
  effectivePriceListId: string | null;
  /** Highest pack version applied + acked. */
  version: number;
  /** When the pack was last applied on this device (age for S-E4.4). */
  appliedAt: string;
  hasForcedChanges: boolean;
};

export type PackProduct = {
  skuId: string;
  skuCode: string;
  name: string;
  barcode: string | null;
  pluCode: string | null;
  hsnCode: string | null;
  /** Pack selling price; null when no price in the pack (never invented). */
  price: number | null;
  mrp: number | null;
  /** GST rate from the pack HSN master; null when unknown — fail
   *  closed, never silent 0% (Slice 6 S-E2.4). */
  taxRate: number | null;
  sellable: boolean;
  blockReason: string | null;
};

const META_KEY = 'pack-meta';

function entryKey(entry: MasterPackEntry): string {
  return `${entry.scopeKey}|${entry.entityType}|${entry.entityId}`;
}

function parsePayload(payload: string): Record<string, unknown> {
  try {
    const parsed: unknown = JSON.parse(payload);
    return typeof parsed === 'object' && parsed !== null
      ? (parsed as Record<string, unknown>)
      : {};
  } catch {
    return {};
  }
}

function asString(value: unknown): string | null {
  return typeof value === 'string' && value ? value : null;
}

function asNumber(value: unknown): number | null {
  return typeof value === 'number' && Number.isFinite(value) ? value : null;
}

/**
 * Apply snapshot/delta entries to the stored pack (server wins: replace
 * wholesale). DELETE removes the row; BLOCK keeps a tombstone so the
 * till warns instead of selling a stale copy. Returns the new meta;
 * the caller acks the version to the server only after this resolves
 * (durable write first, ack second).
 */
export async function applyPackEntries(
  entries: MasterPackEntry[],
  meta: PackMeta,
  store: KvStore = packStore,
  metaKv: KvStore = metaStore,
): Promise<PackMeta> {
  for (const entry of entries) {
    if (entry.operation === 'DELETE') {
      await store.delete(entryKey(entry));
    } else {
      await store.put(entryKey(entry), entry);
    }
  }
  const next: PackMeta = {
    ...meta,
    appliedAt: new Date().toISOString(),
    hasForcedChanges: entries.some((e) => e.isForced) || meta.hasForcedChanges,
  };
  await metaKv.put(META_KEY, next);
  return next;
}

/** Replace the whole pack with a fresh snapshot. */
export async function replacePackSnapshot(
  entries: MasterPackEntry[],
  meta: PackMeta,
  store: KvStore = packStore,
  metaKv: KvStore = metaStore,
): Promise<PackMeta> {
  await store.clear();
  return applyPackEntries(entries, { ...meta, hasForcedChanges: false }, store, metaKv);
}

export async function loadPackMeta(
  metaKv: KvStore = metaStore,
): Promise<PackMeta | null> {
  return metaKv.get<PackMeta>(META_KEY);
}

export async function loadPackEntries(
  store: KvStore = packStore,
): Promise<MasterPackEntry[]> {
  return store.all<MasterPackEntry>();
}

/**
 * Derive sellable products from pack entries: SKU (ALL scope) + PRICE
 * (effective price-list scope) + HSN tax + ASSORTMENT (store scope).
 * A store with assortment rows sells only LISTED SKUs (Slice 4 rule);
 * blocked/recalled/deactivated SKUs stay visible as blocked so a scan
 * warns with the reason instead of silently missing.
 */
export function packProducts(
  entries: MasterPackEntry[],
  storeId: string,
  effectivePriceListId: string | null,
): PackProduct[] {
  const prices = new Map<string, { price: number | null; mrp: number | null }>();
  const hsnRates = new Map<string, number>();
  const assortment = new Map<string, { status: string; reason: string | null }>();
  for (const entry of entries) {
    const payload = parsePayload(entry.payload);
    if (entry.entityType === 'PRICE'
      && effectivePriceListId
      && entry.scopeKey === `PRICELIST:${effectivePriceListId}`) {
      prices.set(entry.entityId, {
        price: asNumber(payload.sellingPrice),
        mrp: asNumber(payload.mrp),
      });
    } else if (entry.entityType === 'HSN') {
      const code = asString(payload.hsnCode);
      const rate = asNumber(payload.gstRate);
      if (code && rate !== null) hsnRates.set(code, rate);
    } else if (entry.entityType === 'ASSORTMENT'
      && entry.scopeKey === `STORE:${storeId}`) {
      assortment.set(entry.entityId, {
        status: asString(payload.status) ?? (entry.isSellable ? 'LISTED' : 'BLOCKED'),
        reason: asString(payload.reason),
      });
    }
  }
  const hasAssortment = assortment.size > 0;
  const products: PackProduct[] = [];
  for (const entry of entries) {
    if (entry.entityType !== 'SKU' || entry.scopeKey !== 'ALL') continue;
    const payload = parsePayload(entry.payload);
    const skuId = entry.entityId;
    const hsnCode = asString(payload.hsnCode);
    const price = prices.get(skuId);
    const listed = assortment.get(skuId);
    let sellable = entry.isSellable;
    let blockReason: string | null = sellable
      ? null
      : 'Blocked/deactivated in the master pack.';
    if (listed && listed.status !== 'LISTED') {
      sellable = false;
      blockReason = `${listed.status} at this store${listed.reason ? `: ${listed.reason}` : ''}`;
    } else if (!listed && hasAssortment) {
      sellable = false;
      blockReason = 'Not listed in this store\u2019s assortment.';
    }
    products.push({
      skuId,
      skuCode: asString(payload.skuCode) ?? skuId,
      name: asString(payload.name) ?? asString(payload.skuCode) ?? skuId,
      barcode: asString(payload.barcode),
      pluCode: asString(payload.pluCode),
      hsnCode,
      price: price?.price ?? null,
      mrp: price?.mrp ?? null,
      taxRate: hsnCode ? (hsnRates.get(hsnCode) ?? null) : null,
      sellable,
      blockReason,
    });
  }
  return products.sort((a, b) => a.name.localeCompare(b.name));
}

/** Search pack products: barcode/PLU/SKU exact first, then name contains. */
export function searchPackProducts(
  products: PackProduct[],
  code: string,
): PackProduct[] {
  const query = code.trim().toLowerCase();
  if (!query) return [];
  const exact = products.filter(
    (p) =>
      p.barcode?.trim().toLowerCase() === query
      || p.pluCode?.trim().toLowerCase() === query
      || p.skuCode.trim().toLowerCase() === query,
  );
  const byName = products.filter((p) =>
    p.name.toLowerCase().includes(query),
  );
  const seen = new Set<string>();
  const ordered: PackProduct[] = [];
  for (const product of [...exact, ...byName]) {
    if (!seen.has(product.skuId)) {
      seen.add(product.skuId);
      ordered.push(product);
    }
  }
  return ordered;
}

/** Pack age in hours; null when no pack has been applied. */
export function packAgeHours(
  meta: PackMeta | null,
  now: Date = new Date(),
): number | null {
  if (!meta) return null;
  return (now.getTime() - new Date(meta.appliedAt).getTime()) / 3_600_000;
}

export function packAgeLabel(meta: PackMeta | null, now: Date = new Date()): string {
  const hours = packAgeHours(meta, now);
  if (hours === null) return 'no master pack on this device yet';
  if (hours < 1) return `price book v${meta!.version}, synced under an hour ago`;
  if (hours < 48) return `price book v${meta!.version}, synced ${Math.floor(hours)}h ago`;
  return `price book v${meta!.version}, synced ${Math.floor(hours / 24)}d ago`;
}

/** Privacy-scoped customer row from the device pack (Slice 10 Part B):
 * phone/name/tier/points/udhaar/consent only — no addresses/PII beyond
 * till need. Balances are as-of the pack snapshot, labelled stale. */
export type PackCustomer = {
  customerId: string;
  phone: string | null;
  fullName: string | null;
  tier: string | null;
  pointsBalance: number;
  udhaarLimit: number;
  udhaarBalance: number;
  marketingConsent: boolean;
  status: string;
  snapshotAt: string | null;
  mergedIntoCustomerId: string | null;
  erased: boolean;
  packVersion: number;
};

export function packCustomers(entries: MasterPackEntry[]): PackCustomer[] {
  const customers: PackCustomer[] = [];
  for (const entry of entries) {
    if (entry.entityType !== 'CUSTOMER' || entry.scopeKey !== 'ALL') continue;
    const payload = parsePayload(entry.payload);
    customers.push({
      customerId: entry.entityId,
      phone: asString(payload.phone),
      fullName: asString(payload.fullName),
      tier: asString(payload.tier),
      pointsBalance: asNumber(payload.pointsBalance) ?? 0,
      udhaarLimit: asNumber(payload.udhaarLimit) ?? 0,
      udhaarBalance: asNumber(payload.udhaarBalance) ?? 0,
      marketingConsent: payload.marketingConsent === true,
      status: asString(payload.status) ?? 'ACTIVE',
      snapshotAt: asString(payload.snapshotAt),
      mergedIntoCustomerId: asString(payload.mergedIntoCustomerId),
      erased: payload.erased === true,
      packVersion: entry.packVersion,
    });
  }
  return customers;
}

/** Offline phone lookup in the pack. Merged tombstone resolves to the
 * survivor row; erased/inactive never resolves for selling. */
export function findPackCustomerByPhone(
  customers: PackCustomer[], normalizedPhone: string,
): PackCustomer | null {
  const hit = customers.find((c) => c.phone === normalizedPhone && !c.erased);
  if (!hit) return null;
  if (hit.mergedIntoCustomerId) {
    return customers.find(
      (c) => c.customerId === hit.mergedIntoCustomerId && !c.erased) ?? null;
  }
  return hit.status === 'ACTIVE' ? hit : null;
}
