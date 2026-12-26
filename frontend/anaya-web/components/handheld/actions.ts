// Server Actions for the handheld hub (Slice 7). 'use server' — the token
// never reaches the browser. Plain-language errors; unreachable is
// reported as unreachable (the hub then offers offline capture), never
// dressed up as demo data.
'use server';

import { getAtp } from '@/lib/inventory-api';
import {
  cancelHandheldTask,
  claimHandheldTask,
  completeHandheldTask,
  createHandheldTask,
  createBatch,
  dispatchTransfer,
  listHandheldTasks,
  listLabelJobs,
  lookupBarcode,
  markLabelFailed,
  markLabelPrinted,
  priceCheck,
  queueLabelJob,
  reprintLabel,
  releaseHandheldTask,
  reportHandheldProgress,
  scanDeduct,
  scanPick,
  type BarcodeLookup,
  type HandheldTask,
  type LabelPrintJob,
  type PriceCheck,
  type ScanDeductResult,
} from '@/lib/handheld-api';

export type ActionResult<T> = {
  ok: boolean;
  data: T | null;
  error?: string;
  unreachable?: boolean;
};

function wrap<T>(result: {
  ok: boolean;
  status: number;
  kind: string;
  data: T | null;
}, what: string): ActionResult<T> {
  if (result.ok && result.data !== null) return { ok: true, data: result.data };
  if (result.kind === 'unreachable') {
    return { ok: false, data: null, unreachable: true, error: `${what}: server unreachable.` };
  }
  if (result.status === 404) return { ok: false, data: null, error: `${what}: not found.` };
  if (result.status === 409) {
    return { ok: false, data: null, error: `${what}: refused by a stock/task guard (conflict). Check quantities and try again.` };
  }
  if (result.status === 401 || result.status === 403) {
    return { ok: false, data: null, error: `${what}: not permitted for this sign-in (status ${result.status}).` };
  }
  return { ok: false, data: null, error: `${what} failed (status ${result.status}).` };
}

export async function lookupBarcodeAction(
  code: string,
): Promise<ActionResult<BarcodeLookup>> {
  return wrap(await lookupBarcode(code), 'Barcode lookup');
}

export async function priceCheckAction(
  skuId: string,
  storeId: string,
): Promise<ActionResult<{ price: PriceCheck; availableHere: number | null }>> {
  const price = wrap(await priceCheck(skuId, storeId), 'Price check');
  if (!price.ok || !price.data) return { ...price, data: null };
  const atp = await getAtp(skuId, storeId);
  return {
    ok: true,
    data: {
      price: price.data,
      availableHere: atp.live && atp.data ? atp.data.availableQty : null,
    },
  };
}

export async function scanDeductAction(input: {
  skuId: string;
  storeId: string;
  qty: number;
  idempotencyKey: string;
  deviceId: string | null;
}): Promise<ActionResult<ScanDeductResult>> {
  return wrap(
    await scanDeduct({ ...input, batchId: null, reference: 'handheld-register' }),
    'Register/deduct',
  );
}

export async function listTasksAction(
  storeId: string,
): Promise<ActionResult<HandheldTask[]>> {
  const result = await listHandheldTasks(storeId);
  const wrapped = wrap(result, 'Task inbox');
  return { ...wrapped, data: wrapped.data ? wrapped.data.items : null };
}

export async function claimTaskAction(
  id: string,
  deviceId: string | null,
): Promise<ActionResult<HandheldTask>> {
  return wrap(await claimHandheldTask(id, deviceId), 'Claim task');
}

export async function progressTaskAction(
  id: string,
  scannedLines: number,
  scannedQty: number,
): Promise<ActionResult<HandheldTask>> {
  return wrap(await reportHandheldProgress(id, scannedLines, scannedQty), 'Task progress');
}

export async function completeTaskAction(
  id: string,
  note: string | null,
): Promise<ActionResult<HandheldTask>> {
  return wrap(await completeHandheldTask(id, note), 'Complete task');
}

export async function listLabelsAction(
  storeId: string,
): Promise<ActionResult<LabelPrintJob[]>> {
  const result = await listLabelJobs(storeId);
  const wrapped = wrap(result, 'Label queue');
  return { ...wrapped, data: wrapped.data ? wrapped.data.items : null };
}

export async function queueLabelAction(input: {
  storeId: string;
  deviceId: string | null;
  template: string;
  payload: string;
  copies: number;
}): Promise<ActionResult<LabelPrintJob>> {
  return wrap(
    await queueLabelJob({ ...input, renderedPayload: null }),
    'Queue label',
  );
}

export async function labelPrintedAction(id: string): Promise<ActionResult<LabelPrintJob>> {
  return wrap(await markLabelPrinted(id), 'Mark printed');
}

export async function labelFailedAction(
  id: string,
  reason: string,
): Promise<ActionResult<LabelPrintJob>> {
  return wrap(await markLabelFailed(id, reason), 'Mark failed');
}

export async function labelReprintAction(id: string): Promise<ActionResult<LabelPrintJob>> {
  return wrap(await reprintLabel(id), 'Reprint label');
}

export async function createBatchAction(input: {
  skuId: string;
  batchCode: string;
  expiryDate: string | null;
}): Promise<ActionResult<{ id: string; batchCode: string; expiryDate: string | null }>> {
  return wrap(
    await createBatch({ ...input, manufacturingDate: null }),
    'Create batch',
  );
}

export async function scanPickAction(input: {
  pickId: string;
  skuId: string;
  qty: number;
  locationCode: string;
  cartonCode: string | null;
  expectedSkuId: string | null;
  qtyOrdered: number | null;
}): Promise<
  ActionResult<{
    line: { qtyPicked: number; cartonCode: string | null };
    isShortPick: boolean;
    shortPickPrompt: string | null;
  }>
> {
  return wrap(
    await scanPick({ ...input, locationId: null }),
    'Scan pick',
  );
}

export async function dispatchAction(input: {
  transferId: string;
  scannedLines: { skuId: string; qty: number }[];
}): Promise<ActionResult<{ id: string; status: string }>> {
  return wrap(await dispatchTransfer(input), 'Dispatch');
}

// Slice B task lifecycle.

export async function createTaskAction(input: {
  storeId: string; deviceId: string | null; taskType: string; title: string;
  reference: string | null; expectedLines: number;
}): Promise<ActionResult<HandheldTask>> {
  if (!input.storeId || !input.title.trim() || !input.taskType.trim())
    return { ok: false, data: null, error: 'Store, task type and title are required.' };
  return wrap(await createHandheldTask({ ...input, operatorId: null }), 'Create task');
}
export async function cancelTaskAction(id: string, note: string | null): Promise<ActionResult<HandheldTask>> {
  return wrap(await cancelHandheldTask(id, note), 'Cancel task');
}
export async function releaseTaskAction(id: string, note: string | null): Promise<ActionResult<HandheldTask>> {
  return wrap(await releaseHandheldTask(id, note), 'Release task');
}
