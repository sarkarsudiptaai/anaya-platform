import { describe, expect, it } from 'vitest';
import { MemoryKvStore, OfflineStorageError, type KvStore } from './idb';
import {
  allocateSequence,
  draftGrandTotal,
  enqueueDraft,
  exportQueue,
  loadQueue,
  migrateLegacyQueue,
  newOfflineDraft,
  pendingEntries,
  queueAgeEscalation,
  queueSummary,
  removeDraft,
  updateDraft,
} from './offline-queue';

function draft(sequence: number, invoice = `INV-${sequence}`) {
  return newOfflineDraft({
    deviceSequence: sequence,
    deviceId: 'device-1',
    invoiceNumber: invoice,
    idempotencyKey: `idem-${sequence}`,
    storeId: 'store-1',
    tillId: 'till-1',
    daySessionId: 'session-1',
    lines: [{ skuId: 'sku-1', qty: 1, unitPrice: 100, discount: 0, taxRate: 5, batchId: null }],
    payments: [{ method: 'CASH', amount: 105, reference: null }],
  });
}

describe('durable offline queue (S-E4.1)', () => {
  it('enqueue is write-confirmed and survives reload (new store read)', async () => {
    const store = new MemoryKvStore();
    await enqueueDraft(draft(1), store);
    const reloaded = await loadQueue(store);
    expect(reloaded).toHaveLength(1);
    expect(reloaded[0].grandTotal).toBe(100); // tax-inclusive charged price
    expect(reloaded[0].status).toBe('QUEUED');
  });

  it('storage failure rejects — never silent loss', async () => {
    const failing: KvStore = {
      get: async () => null,
      put: async () => {
        throw new OfflineStorageError('Device storage is full', 'QuotaExceededError');
      },
      delete: async () => undefined,
      all: async () => [],
      clear: async () => undefined,
    };
    await expect(enqueueDraft(draft(1), failing)).rejects.toBeInstanceOf(
      OfflineStorageError,
    );
  });

  it('sequence allocation is durable and monotonic', async () => {
    const meta = new MemoryKvStore();
    expect(await allocateSequence(meta)).toBe(1);
    expect(await allocateSequence(meta)).toBe(2);
  });

  it('FAILED entry clears only after export + manager override (S-E4.6)', async () => {
    const store = new MemoryKvStore();
    const entry = draft(1);
    await enqueueDraft(entry, store);
    await updateDraft(entry.localId, { status: 'FAILED', error: 'rejected' }, store);
    await expect(removeDraft(entry.localId, {}, store)).rejects.toThrow(/Export/);
    await exportQueue(store);
    await expect(removeDraft(entry.localId, {}, store)).rejects.toThrow(/manager/);
    const after = await removeDraft(
      entry.localId,
      { managerOverride: { approverName: 'Meera', reason: 'exported, re-entered' } },
      store,
    );
    expect(after).toHaveLength(0);
  });

  it('summary + age escalation', async () => {
    const store = new MemoryKvStore();
    const old = { ...draft(1), createdAt: new Date(Date.now() - 80 * 3600_000).toISOString() };
    await enqueueDraft(old, store);
    await enqueueDraft(draft(2), store);
    const entries = await loadQueue(store);
    const summary = queueSummary(entries);
    expect(summary.queued).toBe(2);
    expect(summary.pendingValue).toBe(200); // 2 x ₹100 inclusive
    expect(queueAgeEscalation(entries)).toBe('escalate');
    expect(pendingEntries(entries).map((e) => e.deviceSequence)).toEqual([1, 2]);
  });

  it('legacy localStorage queue migrates once, cleared after confirm', async () => {
    const store = new MemoryKvStore();
    const meta = new MemoryKvStore();
    const legacy = [{
      localId: 'legacy-1', invoiceNumber: 'INV-OLD', idempotencyKey: 'k1',
      storeId: 's', tillId: 't', daySessionId: 'd',
      lines: [{ skuId: 'sku', qty: 2, unitPrice: 50, discount: 0, taxRate: 0, batchId: null }],
      payments: [{ method: 'CASH', amount: 100, reference: null }],
      createdAt: new Date().toISOString(), status: 'QUEUED',
    }];
    let removed = false;
    const storage = {
      getItem: () => JSON.stringify(legacy),
      removeItem: () => { removed = true; },
    };
    expect(await migrateLegacyQueue(store, meta, storage)).toBe(1);
    expect(removed).toBe(true);
    const entries = await loadQueue(store);
    expect(entries[0].invoiceNumber).toBe('INV-OLD');
    expect(entries[0].deviceSequence).toBe(1);
    expect(await migrateLegacyQueue(store, meta, storage)).toBe(0);
  });

  it('draft total is the tax-inclusive charged value (Slice 6)', () => {
    expect(draftGrandTotal([
      { skuId: 'a', qty: 2, unitPrice: 100, discount: 10, taxRate: 5, batchId: null },
    ])).toBe(190);
  });
});
