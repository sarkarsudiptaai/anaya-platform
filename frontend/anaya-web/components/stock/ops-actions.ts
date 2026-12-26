// Server Actions for warehouse + inventory ops. Live only, honest errors,
// permission enforced by backend (warehouse.write / inventory.write).
'use server';
import { revalidatePath } from 'next/cache';
import {
  approveAdjustment, createAdjustment, createReasonCode, postAdjustment,
  rejectAdjustment, releaseQuarantine, submitAdjustment,
} from '@/lib/inventory-api';
import {
  addStockTransferLine, cancelStockTransfer, createStockTransfer,
  createStorageLocation, createWarehouse, dispatchStockTransfer,
  getTransferLines, receiveStockTransfer,
} from '@/lib/warehouse-api';

export type OpsResult = { ok: boolean; error?: string; notice?: string };
const fail = (error?: string): OpsResult => ({ ok: false, error: error ?? 'Something went wrong.' });

export async function createWarehouseAction(input: {
  code: string; name: string; storeId: string; address: string;
}): Promise<OpsResult> {
  if (!input.code.trim() || !input.name.trim()) return fail('Warehouse code and name are required.');
  const r = await createWarehouse({
    code: input.code.trim(), name: input.name.trim(),
    storeId: input.storeId || null, address: input.address.trim() || null,
  });
  if (!r.ok) return fail(r.error);
  revalidatePath('/app/stock/warehouse');
  return { ok: true, notice: `Warehouse ${r.data?.name ?? ''} created.` };
}
export async function createLocationAction(input: {
  warehouseId: string; code: string; zone: string; capacity: string;
}): Promise<OpsResult> {
  if (!input.warehouseId || !input.code.trim()) return fail('Choose a warehouse and give the location a code.');
  const capacity = input.capacity.trim() === '' ? null : Number(input.capacity);
  if (capacity !== null && (!Number.isFinite(capacity) || capacity < 0)) return fail('Capacity must be zero or more.');
  const r = await createStorageLocation({
    warehouseId: input.warehouseId, code: input.code.trim(),
    zone: input.zone.trim() || null, capacity,
  });
  if (!r.ok) return fail(r.error);
  revalidatePath('/app/stock/warehouse');
  return { ok: true, notice: `Location ${r.data?.code ?? ''} created.` };
}
/** Create transfer + its single line in one step (minimal screen). */
export async function createTransferAction(input: {
  transferNumber: string; fromStoreId: string; toStoreId: string; skuId: string; qty: number;
}): Promise<OpsResult> {
  if (!input.transferNumber.trim()) return fail('Give the transfer a number.');
  if (!input.fromStoreId || !input.toStoreId) return fail('Choose both stores.');
  if (input.fromStoreId === input.toStoreId) return fail('From and to stores must differ.');
  if (!input.skuId || !Number.isFinite(input.qty) || input.qty <= 0) return fail('Choose a product and quantity above zero.');
  const created = await createStockTransfer({
    transferNumber: input.transferNumber.trim(),
    fromStoreId: input.fromStoreId, toStoreId: input.toStoreId,
    idempotencyKey: `transfer-${input.transferNumber.trim()}`,
  });
  if (!created.ok || created.data === null) return fail(created.error);
  if (created.data.status === 'DRAFT') {
    const line = await addStockTransferLine(created.data.id, { skuId: input.skuId, qty: input.qty });
    if (!line.ok) {
      revalidatePath('/app/stock/warehouse');
      return fail(`Transfer created but line failed: ${line.error ?? ''} Add/check lines before dispatch.`);
    }
  }
  revalidatePath('/app/stock/warehouse');
  return { ok: true, notice: `Transfer ${created.data.transferNumber} created (DRAFT) — dispatch it when packed.` };
}
export async function dispatchTransferAction(id: string): Promise<OpsResult> {
  const r = await dispatchStockTransfer(id);
  if (!r.ok) return fail(r.error);
  revalidatePath('/app/stock/warehouse');
  return { ok: true, notice: `Transfer ${r.data?.transferNumber ?? ''} dispatched — stock is in transit.` };
}
/** Receive full sent quantities (minimal screen; short receipt via API). */
export async function receiveTransferAction(id: string): Promise<OpsResult> {
  const lines = await getTransferLines(id);
  if (!lines.live || lines.data === null) return fail(`Could not load transfer lines (service answered ${lines.status}).`);
  if (lines.data.length === 0) return fail('This transfer has no lines to receive.');
  const r = await receiveStockTransfer(id, lines.data.map((l) => ({
    transferLineId: l.id, qtyReceived: l.qty,
  })));
  if (!r.ok) return fail(r.error);
  revalidatePath('/app/stock/warehouse');
  revalidatePath('/app/stock/check');
  return { ok: true, notice: `Transfer ${r.data?.transferNumber ?? ''} received into the destination store.` };
}
export async function cancelTransferAction(id: string): Promise<OpsResult> {
  const r = await cancelStockTransfer(id);
  if (!r.ok) return fail(r.error);
  revalidatePath('/app/stock/warehouse');
  return { ok: true, notice: `Transfer ${r.data?.transferNumber ?? ''} cancelled.` };
}

export async function createReasonCodeAction(code: string, description: string): Promise<OpsResult> {
  if (!code.trim()) return fail('Give the reason code a code, e.g. COUNT_CORRECTION.');
  const r = await createReasonCode({
    code: code.trim().toUpperCase(), category: 'ADJUSTMENT',
    description: description.trim() || null,
  });
  if (!r.ok) return fail(r.error);
  revalidatePath('/app/stock/check');
  return { ok: true, notice: `Reason code ${r.data?.code ?? ''} created.` };
}
export async function createAdjustmentAction(input: {
  skuId: string; storeId: string; qtyDelta: number; reasonCode: string;
}): Promise<OpsResult> {
  if (!input.skuId || !input.storeId) return fail('Choose a product and store.');
  if (!Number.isFinite(input.qtyDelta) || input.qtyDelta === 0) return fail('Quantity change cannot be zero (use − for stock out).');
  if (!input.reasonCode) return fail('Choose a reason code.');
  const r = await createAdjustment(input);
  if (!r.ok) return fail(r.error);
  revalidatePath('/app/stock/check');
  return { ok: true, notice: 'Adjustment created as DRAFT — submit it for approval. Note: the creator cannot approve their own adjustment.' };
}
export async function adjustmentStepAction(
  id: string, step: 'submit' | 'approve' | 'reject' | 'post',
): Promise<OpsResult> {
  const r = step === 'submit' ? await submitAdjustment(id)
    : step === 'approve' ? await approveAdjustment(id)
    : step === 'reject' ? await rejectAdjustment(id)
    : await postAdjustment(id);
  if (!r.ok) return fail(r.error);
  revalidatePath('/app/stock/check');
  return { ok: true, notice: `Adjustment is now ${r.data?.status ?? step}.` };
}
export async function releaseQuarantineAction(input: {
  skuId: string; storeId: string; qty: number;
}): Promise<OpsResult> {
  if (!Number.isFinite(input.qty) || input.qty <= 0) return fail('Release quantity must be above zero.');
  const r = await releaseQuarantine(input);
  if (!r.ok) return fail(r.error);
  revalidatePath('/app/stock/check');
  return { ok: true, notice: 'Quarantined stock released back to available.' };
}
