// Durable offline outbox for the POS till (Slice 5, S-E4.1/S-E4.6).
//
// IndexedDB-backed (lib/idb.ts), write-confirmed: enqueue resolves only
// after the transaction commits, and storage failure REJECTS so the till
// alarms and keeps the sale on screen — a paid sale is never silently
// lost the way the old best-effort localStorage queue could lose it.
// Legacy localStorage entries are migrated once, and the legacy copy is
// cleared only after the IndexedDB write is confirmed.
//
// A queued entry is a REAL document the server has not confirmed yet.
// Until ingestion acks it (SYNCED with serverSaleId), the UI labels it
// queued-not-synced. Demo-mode sales never enter this queue.
// FAILED/CONFLICT entries cannot be cleared without a queue export and
// a manager override (S-E4.6).

import { metaStore, queueStore, type KvStore } from './idb';

export type OfflineQueueStatus =
  | 'QUEUED'
  | 'SYNCING'
  | 'SYNCED'
  | 'FAILED'
  | 'CONFLICT';

export type OfflineDocumentType =
  | 'SALE'
  | 'RETURN'
  | 'COUNT'
  | 'RECEIVE_DRAFT'
  | 'PICK_CONFIRM'
  | 'SCAN_DEDUCT';

export type OfflineLineDraft = {
  skuId: string;
  qty: number;
  unitPrice: number;
  discount: number;
  taxRate: number;
  batchId: string | null;
  /** Prices are tax-inclusive (Slice 6); ingestion extracts the tax. */
  taxInclusive?: boolean;
  hsnCode?: string | null;
  /** Stock snapshot on the device at capture (oversell check, S-E4.4). */
  stockSnapshotQty?: number | null;
  /** Handheld lines (Slice 7): PO/pick line, warehouse location, carton. */
  referenceLineId?: string | null;
  locationId?: string | null;
  cartonCode?: string | null;
};

export type OfflinePaymentDraft = {
  method: string;
  amount: number;
  reference: string | null;
  status?: string | null;
  /** Udhaar due date (CREDIT tender, Slice 10 Part B). */
  dueDate?: string | null;
};

export type OfflineOverride = {
  approverName: string;
  approverId?: string | null;
  reason: string;
};

export type OfflineSaleDraft = {
  localId: string;
  documentType: OfflineDocumentType;
  /** Per-device monotonic sequence (allocated durably, gaps are reported). */
  deviceSequence: number;
  deviceId: string | null;
  invoiceNumber: string;
  idempotencyKey: string;
  storeId: string;
  tillId: string;
  daySessionId: string | null;
  customerId?: string | null;
  customerPhone?: string | null;
  cashierId?: string | null;
  packVersionUsed?: number | null;
  grandTotal: number;
  reference?: string | null;
  lines: OfflineLineDraft[];
  payments: OfflinePaymentDraft[];
  override?: OfflineOverride | null;
  createdAt: string;
  status: OfflineQueueStatus;
  attempts: number;
  lastAttemptAt?: string;
  nextRetryAt?: string;
  error?: string;
  rejectReasonCode?: string;
  conflicts?: { conflictType: string; detail: string }[];
  serverSaleId?: string;
  serverBusinessDate?: string;
  syncedAt?: string;
  exportedAt?: string;
};

export const QUEUE_CHANGED_EVENT = 'anaya-offline-queue-changed';

export function notifyQueueChanged(): void {
  if (typeof window !== 'undefined') {
    window.dispatchEvent(new Event(QUEUE_CHANGED_EVENT));
  }
}

function newLocalId(): string {
  const cryptoRef = (globalThis as { crypto?: Crypto }).crypto;
  if (cryptoRef && typeof cryptoRef.randomUUID === 'function') {
    return cryptoRef.randomUUID();
  }
  return `offline-${Date.now().toString(36)}-${Math.random()
    .toString(36)
    .slice(2, 10)}`;
}

export function lineTotal(line: OfflineLineDraft): number {
  // Tax-inclusive charged price stands (Slice 5/6): total is the
  // discounted inclusive value; tax is extracted server-side.
  const discounted = line.qty * line.unitPrice - line.discount;
  return Math.round(discounted * 100) / 100;
}

export function draftGrandTotal(lines: OfflineLineDraft[]): number {
  return Math.round(lines.reduce((sum, l) => sum + lineTotal(l), 0) * 100) / 100;
}

export function newOfflineDraft(input: {
  documentType?: OfflineDocumentType;
  deviceSequence: number;
  deviceId: string | null;
  invoiceNumber: string;
  idempotencyKey: string;
  storeId: string;
  tillId: string;
  daySessionId: string | null;
  customerId?: string | null;
  customerPhone?: string | null;
  cashierId?: string | null;
  packVersionUsed?: number | null;
  reference?: string | null;
  lines: OfflineLineDraft[];
  payments: OfflinePaymentDraft[];
  override?: OfflineOverride | null;
  grandTotal?: number;
}): OfflineSaleDraft {
  return {
    localId: newLocalId(),
    documentType: input.documentType ?? 'SALE',
    deviceSequence: input.deviceSequence,
    deviceId: input.deviceId,
    invoiceNumber: input.invoiceNumber,
    idempotencyKey: input.idempotencyKey,
    storeId: input.storeId,
    tillId: input.tillId,
    daySessionId: input.daySessionId,
    customerId: input.customerId ?? null,
    customerPhone: input.customerPhone ?? null,
    cashierId: input.cashierId ?? null,
    packVersionUsed: input.packVersionUsed ?? null,
    grandTotal: input.grandTotal ?? draftGrandTotal(input.lines),
    reference: input.reference ?? null,
    lines: input.lines,
    payments: input.payments,
    override: input.override ?? null,
    createdAt: new Date().toISOString(),
    status: 'QUEUED',
    attempts: 0,
  };
}

// Durable queue operations. Every write is confirmed by the store; a
// failure throws OfflineStorageError to the caller (never swallowed).

export async function loadQueue(
  store: KvStore = queueStore,
): Promise<OfflineSaleDraft[]> {
  const entries = await store.all<OfflineSaleDraft>();
  return entries.sort((a, b) => a.deviceSequence - b.deviceSequence);
}

export async function enqueueDraft(
  draft: OfflineSaleDraft,
  store: KvStore = queueStore,
): Promise<OfflineSaleDraft[]> {
  await store.put(draft.localId, draft);
  notifyQueueChanged();
  return loadQueue(store);
}

export async function updateDraft(
  localId: string,
  patch: Partial<OfflineSaleDraft>,
  store: KvStore = queueStore,
): Promise<OfflineSaleDraft[]> {
  const existing = await store.get<OfflineSaleDraft>(localId);
  if (existing) {
    await store.put(localId, { ...existing, ...patch, localId });
    notifyQueueChanged();
  }
  return loadQueue(store);
}

/**
 * Remove an entry. SYNCED entries clear freely. FAILED/CONFLICT entries
 * need a prior export AND a manager override (S-E4.6) — a failed paid
 * sale must not vanish by tapping Clear.
 */
export async function removeDraft(
  localId: string,
  options: { managerOverride?: OfflineOverride | null } = {},
  store: KvStore = queueStore,
): Promise<OfflineSaleDraft[]> {
  const existing = await store.get<OfflineSaleDraft>(localId);
  if (!existing) return loadQueue(store);
  if (existing.status === 'FAILED' || existing.status === 'CONFLICT') {
    if (!existing.exportedAt) {
      throw new Error(
        'Export the queue before clearing a failed/conflicted entry — it is the only copy of a real document.',
      );
    }
    if (!options.managerOverride?.approverName?.trim()
      || !options.managerOverride?.reason?.trim()) {
      throw new Error(
        'A manager override (name + reason) is required to clear a failed/conflicted entry.',
      );
    }
  }
  await store.delete(localId);
  notifyQueueChanged();
  return loadQueue(store);
}

/** Entries still needing a server ack, oldest sequence first. */
export function pendingEntries(entries: OfflineSaleDraft[]): OfflineSaleDraft[] {
  return entries
    .filter((e) => e.status === 'QUEUED' || e.status === 'FAILED')
    .sort((a, b) => a.deviceSequence - b.deviceSequence);
}

export type QueueSummary = {
  queued: number;
  failed: number;
  conflict: number;
  synced: number;
  pendingValue: number;
  oldestPendingAt: string | null;
  lastSyncedAt: string | null;
};

export function queueSummary(entries: OfflineSaleDraft[]): QueueSummary {
  const pending = entries.filter(
    (e) => e.status === 'QUEUED' || e.status === 'FAILED' || e.status === 'CONFLICT',
  );
  const synced = entries.filter((e) => e.status === 'SYNCED');
  return {
    queued: entries.filter((e) => e.status === 'QUEUED').length,
    failed: entries.filter((e) => e.status === 'FAILED').length,
    conflict: entries.filter((e) => e.status === 'CONFLICT').length,
    synced: synced.length,
    pendingValue: pending.reduce((sum, e) => sum + (e.grandTotal ?? 0), 0),
    oldestPendingAt: pending.length
      ? pending.map((e) => e.createdAt).sort()[0]
      : null,
    lastSyncedAt: synced.length
      ? synced.map((e) => e.syncedAt ?? '').sort().at(-1) || null
      : null,
  };
}

/** Age escalation (S-E4.6): warn after 24h, escalate after 72h. */
export function queueAgeEscalation(
  entries: OfflineSaleDraft[],
  now: Date = new Date(),
): 'none' | 'warn' | 'escalate' {
  const summary = queueSummary(entries);
  if (!summary.oldestPendingAt) return 'none';
  const ageHours =
    (now.getTime() - new Date(summary.oldestPendingAt).getTime()) / 3_600_000;
  if (ageHours >= 72) return 'escalate';
  if (ageHours >= 24) return 'warn';
  return 'none';
}

/** Export the whole queue as JSON (recovery before device wipe, S-E4.6)
 * and stamp entries exported so FAILED clears become possible. */
export async function exportQueue(
  store: KvStore = queueStore,
): Promise<string> {
  const entries = await loadQueue(store);
  const exportedAt = new Date().toISOString();
  for (const entry of entries) {
    await store.put(entry.localId, { ...entry, exportedAt });
  }
  notifyQueueChanged();
  return JSON.stringify({ exportedAt, app: 'anaya-pos', entries }, null, 2);
}

// Per-device sequence allocation (durable in meta store). A crash between
// allocation and enqueue leaves a gap — the server reports gaps as
// conflicts instead of losing documents, by design.

const SEQUENCE_KEY = 'device-sequence';

export async function allocateSequence(
  meta: KvStore = metaStore,
): Promise<number> {
  const current = (await meta.get<number>(SEQUENCE_KEY)) ?? 0;
  const next = current + 1;
  await meta.put(SEQUENCE_KEY, next);
  return next;
}

export async function currentSequence(
  meta: KvStore = metaStore,
): Promise<number> {
  return (await meta.get<number>(SEQUENCE_KEY)) ?? 0;
}

// Legacy localStorage migration (pre-Slice-5 queue). Import once; clear
// legacy only after IndexedDB confirms the write.

const LEGACY_QUEUE_KEY = 'anaya-offline-queue-v1';
const MIGRATED_KEY = 'legacy-queue-migrated';

type LegacyDraft = {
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

export async function migrateLegacyQueue(
  store: KvStore = queueStore,
  meta: KvStore = metaStore,
  storage: Pick<Storage, 'getItem' | 'removeItem'> | undefined =
    typeof localStorage !== 'undefined' ? localStorage : undefined,
): Promise<number> {
  if (!storage) return 0;
  if (await meta.get<boolean>(MIGRATED_KEY)) return 0;
  let legacy: LegacyDraft[] = [];
  try {
    const raw = storage.getItem(LEGACY_QUEUE_KEY);
    legacy = raw ? (JSON.parse(raw) as LegacyDraft[]) : [];
  } catch {
    legacy = [];
  }
  let sequence = await currentSequence(meta);
  let migrated = 0;
  for (const old of legacy) {
    if (!old || typeof old !== 'object' || !old.localId) continue;
    if (await store.get(old.localId)) continue;
    sequence += 1;
    const draft: OfflineSaleDraft = {
      localId: old.localId,
      documentType: 'SALE',
      deviceSequence: sequence,
      deviceId: null,
      invoiceNumber: old.invoiceNumber,
      idempotencyKey: old.idempotencyKey,
      storeId: old.storeId,
      tillId: old.tillId,
      daySessionId: old.daySessionId,
      grandTotal: draftGrandTotal(old.lines ?? []),
      lines: old.lines ?? [],
      payments: old.payments ?? [],
      createdAt: old.createdAt,
      status: old.status === 'SYNCING' ? 'QUEUED' : old.status,
      attempts: 0,
      error: old.error,
      serverSaleId: old.serverSaleId,
      syncedAt: old.syncedAt,
    };
    await store.put(draft.localId, draft);
    migrated += 1;
  }
  await meta.put(SEQUENCE_KEY, sequence);
  await meta.put(MIGRATED_KEY, true);
  storage.removeItem(LEGACY_QUEUE_KEY);
  if (migrated > 0) notifyQueueChanged();
  return migrated;
}
