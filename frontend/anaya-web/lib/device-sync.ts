// Device identity + sync engine logic (Slice 5, S-E4.2/S-E4.4/S-E4.6).
//
// The enrolled device identity (id + credential + store/till binding)
// lives in IndexedDB; offline documents are bound to it and ingestion
// authenticates with the credential. Pure functions here (policy check,
// backoff, ack application) are unit-tested; orchestration lives in the
// queue panel / sync badge via server actions.

import { deviceStore, type KvStore } from './idb';
import {
  pendingEntries,
  queueSummary,
  type OfflineOverride,
  type OfflineSaleDraft,
} from './offline-queue';
import { packAgeHours, type PackMeta } from './master-pack';

export type DeviceIdentity = {
  deviceId: string;
  deviceCode: string;
  credential: string;
  storeId: string;
  tillId: string | null;
  deviceType: string;
  effectivePriceListId: string | null;
  enrolledAt: string;
};

const IDENTITY_KEY = 'self';

export async function loadDeviceIdentity(
  store: KvStore = deviceStore,
): Promise<DeviceIdentity | null> {
  return store.get<DeviceIdentity>(IDENTITY_KEY);
}

export async function saveDeviceIdentity(
  identity: DeviceIdentity,
  store: KvStore = deviceStore,
): Promise<void> {
  await store.put(IDENTITY_KEY, identity);
}

export async function clearDeviceIdentity(
  store: KvStore = deviceStore,
): Promise<void> {
  await store.delete(IDENTITY_KEY);
}

/** Bounded offline authority policy (mirrors POS OfflinePolicyResponse). */
export type OfflinePolicy = {
  maxSaleValue: number;
  maxQueuedValue: number;
  maxQueuedCount: number;
  packWarnAgeHours: number;
  packBlockAgeHours: number;
  offlineReturnCap: number;
  lateAcceptHours: number;
  clockSkewMinutes: number;
};

export const DEFAULT_OFFLINE_POLICY: OfflinePolicy = {
  maxSaleValue: 100000,
  maxQueuedValue: 500000,
  maxQueuedCount: 500,
  packWarnAgeHours: 24,
  packBlockAgeHours: 168,
  offlineReturnCap: 5000,
  lateAcceptHours: 72,
  clockSkewMinutes: 15,
};

export type PolicyVerdict =
  | { level: 'ok' }
  | { level: 'warn'; messages: string[] }
  | { level: 'block'; messages: string[] };

/**
 * Bounded offline authority (S-E4.4): value/count limits and stale-pack
 * warnings/blocks. A block can be overridden by a manager (recorded on
 * the document); without an override the till must not queue the sale.
 */
export function checkOfflinePolicy(input: {
  saleValue: number;
  entries: OfflineSaleDraft[];
  packMeta: PackMeta | null;
  policy?: OfflinePolicy;
  now?: Date;
}): PolicyVerdict {
  const policy = input.policy ?? DEFAULT_OFFLINE_POLICY;
  const summary = queueSummary(input.entries);
  const pendingCount = summary.queued + summary.failed + summary.conflict;
  const warnings: string[] = [];
  const blocks: string[] = [];

  if (input.saleValue > policy.maxSaleValue) {
    blocks.push(
      `Sale value ₹${input.saleValue.toLocaleString('en-IN')} exceeds the offline limit of ₹${policy.maxSaleValue.toLocaleString('en-IN')}.`,
    );
  }
  if (pendingCount + 1 > policy.maxQueuedCount) {
    blocks.push(
      `Offline queue is full (${pendingCount}/${policy.maxQueuedCount} documents). Sync before selling more offline.`,
    );
  }
  if (summary.pendingValue + input.saleValue > policy.maxQueuedValue) {
    blocks.push(
      `Queued offline value would exceed ₹${policy.maxQueuedValue.toLocaleString('en-IN')}. Sync before selling more offline.`,
    );
  }
  const age = packAgeHours(input.packMeta, input.now);
  if (age === null) {
    warnings.push(
      'No master pack on this device — prices are last-seen, check every price against the shelf.',
    );
  } else if (age > policy.packBlockAgeHours) {
    blocks.push(
      `Master pack is ${Math.floor(age / 24)} days old (limit ${Math.floor(policy.packBlockAgeHours / 24)} days). Sync the pack before selling offline.`,
    );
  } else if (age > policy.packWarnAgeHours) {
    warnings.push(
      `Master pack is ${Math.floor(age)}h old — prices/stock may have changed since it synced.`,
    );
  }
  if (blocks.length) return { level: 'block', messages: blocks };
  if (warnings.length) return { level: 'warn', messages: warnings };
  return { level: 'ok' };
}

/** Exponential backoff with cap (S-E4.6): 5s, 10s, 20s … max 5 minutes. */
export function backoffMs(attempts: number): number {
  const base = 5000 * 2 ** Math.max(0, attempts - 1);
  return Math.min(base, 300_000);
}

export function nextRetryAt(attempts: number, now: Date = new Date()): string {
  return new Date(now.getTime() + backoffMs(attempts)).toISOString();
}

/** Documents due for a sync attempt now (backoff respected). */
export function dueEntries(
  entries: OfflineSaleDraft[],
  now: Date = new Date(),
): OfflineSaleDraft[] {
  return pendingEntries(entries).filter(
    (e) => !e.nextRetryAt || new Date(e.nextRetryAt) <= now,
  );
}

// Ingestion wire shapes (mirror POS IngestionDtos).

export type IngestDocument = {
  documentType: string;
  clientDocumentId: string;
  deviceSequence: number;
  idempotencyKey: string;
  invoiceNumber: string | null;
  storeId: string;
  tillId: string;
  daySessionId: string | null;
  customerId: string | null;
  customerPhone: string | null;
  clientCreatedAt: string;
  packVersionUsed: number | null;
  cashierId: string | null;
  grandTotal: number;
  lines: {
    skuId: string;
    qty: number;
    unitPrice: number;
    discount: number;
    taxRate: number;
    batchId: string | null;
    stockSnapshotQty: number | null;
    referenceLineId: string | null;
    locationId: string | null;
    cartonCode: string | null;
  }[];
  payments: {
    method: string;
    amount: number;
    reference: string | null;
    status: string | null;
    dueDate: string | null;
  }[];
  override: OfflineOverride | null;
  reference: string | null;
};

export function toIngestDocument(draft: OfflineSaleDraft): IngestDocument {
  return {
    documentType: draft.documentType,
    clientDocumentId: draft.localId,
    deviceSequence: draft.deviceSequence,
    idempotencyKey: draft.idempotencyKey,
    invoiceNumber: draft.invoiceNumber || null,
    storeId: draft.storeId,
    tillId: draft.tillId,
    daySessionId: draft.daySessionId,
    customerId: draft.customerId ?? null,
    customerPhone: draft.customerPhone ?? null,
    clientCreatedAt: draft.createdAt,
    packVersionUsed: draft.packVersionUsed ?? null,
    cashierId: draft.cashierId ?? null,
    grandTotal: draft.grandTotal,
    lines: draft.lines.map((l) => ({
      skuId: l.skuId,
      qty: l.qty,
      unitPrice: l.unitPrice,
      discount: l.discount,
      taxRate: l.taxRate,
      batchId: l.batchId,
      stockSnapshotQty: l.stockSnapshotQty ?? null,
      referenceLineId: l.referenceLineId ?? null,
      locationId: l.locationId ?? null,
      cartonCode: l.cartonCode ?? null,
    })),
    payments: draft.payments.map((p) => ({
      method: p.method,
      amount: p.amount,
      reference: p.reference,
      status: p.status ?? null,
      dueDate: p.dueDate ?? null,
    })),
    override: draft.override ?? null,
    reference: draft.reference ?? null,
  };
}

export type IngestResult = {
  clientDocumentId: string;
  deviceSequence: number;
  outcome: 'ACCEPTED' | 'ACCEPTED_WITH_CONFLICTS' | 'DUPLICATE' | 'REJECTED';
  serverSaleId: string | null;
  invoiceNumber: string | null;
  businessDate: string | null;
  reasonCode: string | null;
  reason: string | null;
  conflicts: { conflictType: string; detail: string }[];
};

/**
 * Apply one ingestion ack to a queue entry. ACCEPTED/DUPLICATE → SYNCED
 * with the server identity; ACCEPTED_WITH_CONFLICTS → CONFLICT (posted,
 * but a manager decision is open); REJECTED → FAILED with the reason,
 * kept visible, never auto-cleared.
 */
export function applyIngestResult(
  entry: OfflineSaleDraft,
  result: IngestResult,
  now: Date = new Date(),
): OfflineSaleDraft {
  const base = {
    ...entry,
    attempts: entry.attempts + 1,
    lastAttemptAt: now.toISOString(),
  };
  switch (result.outcome) {
    case 'ACCEPTED':
    case 'DUPLICATE':
      return {
        ...base,
        status: 'SYNCED',
        serverSaleId: result.serverSaleId ?? entry.serverSaleId,
        serverBusinessDate: result.businessDate ?? entry.serverBusinessDate,
        syncedAt: now.toISOString(),
        error: undefined,
        rejectReasonCode: undefined,
        conflicts: [],
        nextRetryAt: undefined,
      };
    case 'ACCEPTED_WITH_CONFLICTS':
      return {
        ...base,
        status: 'CONFLICT',
        serverSaleId: result.serverSaleId ?? entry.serverSaleId,
        serverBusinessDate: result.businessDate ?? entry.serverBusinessDate,
        syncedAt: now.toISOString(),
        conflicts: result.conflicts,
        error: result.conflicts.map((c) => c.detail).join(' '),
        nextRetryAt: undefined,
      };
    case 'REJECTED':
      return {
        ...base,
        status: 'FAILED',
        rejectReasonCode: result.reasonCode ?? undefined,
        error: result.reason ?? 'The server refused this document.',
        conflicts: result.conflicts,
        nextRetryAt: nextRetryAt(base.attempts, now),
      };
  }
}

/** Mark an entry failed for a transport error (no ack received). */
export function applyTransportFailure(
  entry: OfflineSaleDraft,
  message: string,
  now: Date = new Date(),
): OfflineSaleDraft {
  const attempts = entry.attempts + 1;
  return {
    ...entry,
    status: 'FAILED',
    attempts,
    lastAttemptAt: now.toISOString(),
    nextRetryAt: nextRetryAt(attempts, now),
    error: message,
  };
}
