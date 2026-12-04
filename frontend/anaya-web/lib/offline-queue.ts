// Browser offline outbox for the POS till (lib/offline-queue.ts).
//
// Client-safe: pure TypeScript + localStorage only. No 'server-only', no
// imports from ./gateway, ./api or any other server module, so a
// 'use client' component can import this freely. The module stores only
// what it is given — it invents no prices, totals or identifiers.
//
// A queued entry is a REAL sale that the gateway has not confirmed yet.
// Until the server confirms it (status SYNCED with serverSaleId), the
// till UI must label it queued-not-synced. Demo-mode sales never enter
// this queue.
//
// localStorage keys:
//   'anaya-offline-queue-v1'  — queued offline sales
//   'anaya-product-cache-v1'  — last-known-price product cache

export type OfflineQueueStatus =
  | 'QUEUED'
  | 'SYNCING'
  | 'SYNCED'
  | 'FAILED'
  | 'CONFLICT';

export type OfflineLineDraft = {
  skuId: string;
  qty: number;
  unitPrice: number;
  discount: number;
  taxRate: number;
  /** Picked batch, or null when the product has no batches. */
  batchId: string | null;
};

export type OfflinePaymentDraft = {
  method: string;
  amount: number;
  reference: string | null;
};

export type OfflineSaleDraft = {
  localId: string;
  invoiceNumber: string;
  idempotencyKey: string;
  storeId: string;
  tillId: string;
  daySessionId: string;
  lines: OfflineLineDraft[];
  payments: OfflinePaymentDraft[];
  createdAt: string;
  status: OfflineQueueStatus;
  error?: string;
  serverSaleId?: string;
  syncedAt?: string;
};

const OFFLINE_QUEUE_KEY = 'anaya-offline-queue-v1';
const PRODUCT_CACHE_KEY = 'anaya-product-cache-v1';

/** True only when browser localStorage can be touched at all. */
function hasLocalStorage(): boolean {
  return typeof localStorage !== 'undefined';
}

function readJsonArray<T>(key: string): T[] {
  if (!hasLocalStorage()) {
    return [];
  }
  try {
    const raw = localStorage.getItem(key);
    if (raw === null) {
      return [];
    }
    const parsed: unknown = JSON.parse(raw);
    if (!Array.isArray(parsed)) {
      return [];
    }
    // Keep only plain objects; a corrupt row must not break the queue.
    return parsed.filter(
      (row): row is T => typeof row === 'object' && row !== null,
    );
  } catch {
    // Corrupt JSON, denied access, or any other storage failure:
    // the queue degrades to empty, it never throws.
    return [];
  }
}

function writeJsonArray<T>(key: string, entries: T[]): void {
  if (!hasLocalStorage()) {
    return;
  }
  try {
    localStorage.setItem(key, JSON.stringify(entries));
  } catch {
    // Quota exceeded, denied access, or any other storage failure:
    // persisting is best-effort, it never throws.
    return;
  }
}

export interface IOfflineQueueStore {
  load(): OfflineSaleDraft[];
  save(entries: OfflineSaleDraft[]): void;
}

export class LocalStorageOfflineQueueStore implements IOfflineQueueStore {
  private readonly key: string;

  constructor(key: string = OFFLINE_QUEUE_KEY) {
    this.key = key;
  }

  load(): OfflineSaleDraft[] {
    return readJsonArray<OfflineSaleDraft>(this.key);
  }

  save(entries: OfflineSaleDraft[]): void {
    writeJsonArray(this.key, entries);
  }
}

export class MemoryOfflineQueueStore implements IOfflineQueueStore {
  private entries: OfflineSaleDraft[] = [];

  load(): OfflineSaleDraft[] {
    return [...this.entries];
  }

  save(entries: OfflineSaleDraft[]): void {
    this.entries = [...entries];
  }
}

/** Local id for a draft, unique per browser. Prefers crypto.randomUUID. */
function newLocalId(): string {
  const cryptoRef = (globalThis as { crypto?: Crypto }).crypto;
  if (cryptoRef && typeof cryptoRef.randomUUID === 'function') {
    return cryptoRef.randomUUID();
  }
  return `offline-${Date.now().toString(36)}-${Math.random()
    .toString(36)
    .slice(2, 10)}`;
}

export function newOfflineDraft(input: {
  invoiceNumber: string;
  idempotencyKey: string;
  storeId: string;
  tillId: string;
  daySessionId: string;
  lines: OfflineLineDraft[];
  payments: OfflinePaymentDraft[];
}): OfflineSaleDraft {
  return {
    localId: newLocalId(),
    invoiceNumber: input.invoiceNumber,
    // The idempotencyKey is what lets the server-side replay dedupe this
    // sale if it is ever sent twice; the caller records the offline flag
    // alongside it when it hands the draft to the replay action.
    idempotencyKey: input.idempotencyKey,
    storeId: input.storeId,
    tillId: input.tillId,
    daySessionId: input.daySessionId,
    lines: input.lines,
    payments: input.payments,
    createdAt: new Date().toISOString(),
    status: 'QUEUED',
  };
}

export function enqueueSale(
  store: IOfflineQueueStore,
  draft: OfflineSaleDraft,
): OfflineSaleDraft[] {
  const entries = store.load();
  const existing = entries.findIndex((entry) => entry.localId === draft.localId);
  if (existing >= 0) {
    // Same localId re-enqueued: replace, never duplicate the sale.
    entries[existing] = draft;
  } else {
    entries.push(draft);
  }
  store.save(entries);
  return store.load();
}

export function updateEntry(
  store: IOfflineQueueStore,
  localId: string,
  patch: Partial<OfflineSaleDraft>,
): OfflineSaleDraft[] {
  const entries = store.load().map((entry) =>
    entry.localId === localId ? { ...entry, ...patch, localId: entry.localId } : entry,
  );
  store.save(entries);
  return store.load();
}

export function removeEntry(
  store: IOfflineQueueStore,
  localId: string,
): OfflineSaleDraft[] {
  const entries = store.load().filter((entry) => entry.localId !== localId);
  store.save(entries);
  return store.load();
}

/** Entries still needing a server confirmation, oldest first. */
export function pendingEntries(entries: OfflineSaleDraft[]): OfflineSaleDraft[] {
  return entries
    .filter((entry) => entry.status === 'QUEUED' || entry.status === 'FAILED')
    .sort((a, b) => a.createdAt.localeCompare(b.createdAt));
}

// ---------------------------------------------------------------------------
// Last-known-price product cache.
//
// The offline till sells cached products at the last price it saw. The
// cashier confirms that price against the shelf; the cache never invents
// a price — lastPrice is null until a live price has been observed.
// ---------------------------------------------------------------------------

export type CachedProduct = {
  skuId: string;
  skuCode: string;
  name: string;
  barcode: string | null;
  lastPrice: number | null;
  lastTaxRate: number;
};

export interface IProductCacheStore {
  load(): CachedProduct[];
  save(products: CachedProduct[]): void;
}

export class LocalStorageProductCacheStore implements IProductCacheStore {
  private readonly key: string;

  constructor(key: string = PRODUCT_CACHE_KEY) {
    this.key = key;
  }

  load(): CachedProduct[] {
    return readJsonArray<CachedProduct>(this.key);
  }

  save(products: CachedProduct[]): void {
    writeJsonArray(this.key, products);
  }
}

export class MemoryProductCacheStore implements IProductCacheStore {
  private products: CachedProduct[] = [];

  load(): CachedProduct[] {
    return [...this.products];
  }

  save(products: CachedProduct[]): void {
    this.products = [...products];
  }
}

/** Insert or replace a product by skuId. */
export function cacheProduct(
  store: IProductCacheStore,
  product: CachedProduct,
): CachedProduct[] {
  const products = store.load();
  const existing = products.findIndex((p) => p.skuId === product.skuId);
  if (existing >= 0) {
    products[existing] = product;
  } else {
    products.push(product);
  }
  store.save(products);
  return store.load();
}

/**
 * Search the cache, in priority order:
 *   1. barcode — exact, trimmed, case-insensitive
 *   2. skuCode — exact, case-insensitive
 *   3. name — contains, case-insensitive
 * Matches keep their priority grouping; an empty query matches nothing.
 */
export function searchCachedProducts(
  products: CachedProduct[],
  code: string,
): CachedProduct[] {
  const query = code.trim();
  if (query === '') {
    return [];
  }
  const lowered = query.toLowerCase();
  const byBarcode = products.filter(
    (p) =>
      p.barcode !== null && p.barcode.trim().toLowerCase() === lowered,
  );
  const bySkuCode = products.filter(
    (p) => p.skuCode.trim().toLowerCase() === lowered,
  );
  const byName = products.filter((p) =>
    p.name.toLowerCase().includes(lowered),
  );
  const seen = new Set<string>();
  const ordered: CachedProduct[] = [];
  for (const product of [...byBarcode, ...bySkuCode, ...byName]) {
    if (!seen.has(product.skuId)) {
      seen.add(product.skuId);
      ordered.push(product);
    }
  }
  return ordered;
}
