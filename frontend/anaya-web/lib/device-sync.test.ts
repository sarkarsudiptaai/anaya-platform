import { describe, expect, it } from 'vitest';
import {
  applyIngestResult,
  applyTransportFailure,
  backoffMs,
  checkOfflinePolicy,
  dueEntries,
  toIngestDocument,
  type IngestResult,
} from './device-sync';
import { newOfflineDraft, type OfflineSaleDraft } from './offline-queue';
import type { PackMeta } from './master-pack';

function draft(sequence = 1, total = 105): OfflineSaleDraft {
  return {
    ...newOfflineDraft({
      deviceSequence: sequence, deviceId: 'd1', invoiceNumber: 'INV-1',
      idempotencyKey: 'k1', storeId: 's', tillId: 't', daySessionId: 'day',
      lines: [{ skuId: 'sku', qty: 1, unitPrice: 100, discount: 0, taxRate: 5, batchId: null, stockSnapshotQty: 3 }],
      payments: [{ method: 'CASH', amount: 105, reference: null, status: 'CAPTURED' }],
    }),
    grandTotal: total,
  };
}

const freshPack: PackMeta = {
  deviceId: 'd1', storeId: 's', effectivePriceListId: 'pl', version: 3,
  appliedAt: new Date().toISOString(), hasForcedChanges: false,
};

describe('bounded offline authority (S-E4.4)', () => {
  it('ok with fresh pack and small sale', () => {
    expect(checkOfflinePolicy({ saleValue: 500, entries: [], packMeta: freshPack }).level).toBe('ok');
  });
  it('blocks over value limit and stale pack; warns on old pack', () => {
    expect(checkOfflinePolicy({ saleValue: 200000, entries: [], packMeta: freshPack }).level).toBe('block');
    const stale = { ...freshPack, appliedAt: new Date(Date.now() - 200 * 3600_000).toISOString() };
    expect(checkOfflinePolicy({ saleValue: 10, entries: [], packMeta: stale }).level).toBe('block');
    const old = { ...freshPack, appliedAt: new Date(Date.now() - 30 * 3600_000).toISOString() };
    expect(checkOfflinePolicy({ saleValue: 10, entries: [], packMeta: old }).level).toBe('warn');
    expect(checkOfflinePolicy({ saleValue: 10, entries: [], packMeta: null }).level).toBe('warn');
  });
});

describe('ingestion ack application (S-E4.2/S-E4.6)', () => {
  const ack = (outcome: IngestResult['outcome']): IngestResult => ({
    clientDocumentId: 'x', deviceSequence: 1, outcome,
    serverSaleId: 'sale-9', invoiceNumber: 'INV-1', businessDate: '2026-12-19',
    reasonCode: outcome === 'REJECTED' ? 'TOTAL_MISMATCH' : null,
    reason: outcome === 'REJECTED' ? 'Total mismatch.' : null,
    conflicts: outcome === 'ACCEPTED_WITH_CONFLICTS'
      ? [{ conflictType: 'PRICE_VARIANCE', detail: 'charged 100, pack 120' }]
      : [],
  });

  it('accepted/duplicate -> SYNCED with server identity', () => {
    const applied = applyIngestResult(draft(), ack('DUPLICATE'));
    expect(applied.status).toBe('SYNCED');
    expect(applied.serverSaleId).toBe('sale-9');
  });
  it('conflicts -> CONFLICT visible; rejected -> FAILED with reason+backoff', () => {
    expect(applyIngestResult(draft(), ack('ACCEPTED_WITH_CONFLICTS')).status).toBe('CONFLICT');
    const rejected = applyIngestResult(draft(), ack('REJECTED'));
    expect(rejected.status).toBe('FAILED');
    expect(rejected.rejectReasonCode).toBe('TOTAL_MISMATCH');
    expect(rejected.nextRetryAt).toBeTruthy();
  });
  it('transport failure keeps document with backoff; due respects it', () => {
    const failed = applyTransportFailure(draft(), 'unreachable');
    expect(failed.status).toBe('FAILED');
    expect(dueEntries([failed])).toHaveLength(0);
    expect(dueEntries([draft()])).toHaveLength(1);
    expect(backoffMs(1)).toBe(5000);
    expect(backoffMs(20)).toBe(300000);
  });
  it('wire document carries sequence/identity/stock snapshot', () => {
    const doc = toIngestDocument(draft(4));
    expect(doc.deviceSequence).toBe(4);
    expect(doc.lines[0].stockSnapshotQty).toBe(3);
    expect(doc.documentType).toBe('SALE');
  });
});
