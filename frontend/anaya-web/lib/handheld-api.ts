// Server-only typed client for handheld scanning (Slice 7, E6) through
// the Gateway. Token never reaches the browser; client components call
// server actions (components/handheld/actions.ts) which call this.
// Shapes mirror backend DTOs (HandheldDtos, BarcodeLookupResponse,
// HandheldStockDtos, BatchDtos). Never throws on network failure.
import 'server-only';

import { gatewayJson, type GatewayResult } from './gateway';

export type BarcodeLookup = {
  sku: {
    id: string;
    skuCode: string;
    name: string;
    barcode: string | null;
    hsnCode: string | null;
    isActive: boolean;
    pluCode: string | null;
  };
  matchKind: string;
  quantity: number | null;
  embeddedPrice: number | null;
  embeddedKind: string | null;
  qtyMultiplier: number;
  barcodeKind: string | null;
  gs1BatchLot: string | null;
  gs1ExpiryDate: string | null;
  gs1Serial: string | null;
};

export type HandheldTask = {
  id: string;
  storeId: string;
  deviceId: string | null;
  operatorId: string | null;
  taskType: string;
  title: string;
  reference: string | null;
  status: string;
  expectedLines: number;
  scannedLines: number;
  scannedQty: number;
  note: string | null;
  claimedAt: string | null;
  completedAt: string | null;
  createdAt: string;
  version: number;
};

export type LabelPrintJob = {
  id: string;
  storeId: string;
  deviceId: string | null;
  template: string;
  payload: string;
  renderedPayload: string | null;
  copies: number;
  status: string;
  failureReason: string | null;
  reprintOfJobId: string | null;
  requestedBy: string | null;
  printedAt: string | null;
  createdAt: string;
  version: number;
};

export type PriceCheck = {
  skuId: string;
  storeId: string;
  skuCode: string | null;
  name: string | null;
  barcode: string | null;
  hsnCode: string | null;
  mrp: number | null;
  sellingPrice: number | null;
  priceListId: string | null;
  sellability: string;
  packVersion: number;
  priceSource: string;
};

export type ScanDeductResult = {
  skuId: string;
  storeId: string;
  qty: number;
  physicalQty: number;
  availableQty: number;
  wasReplay: boolean;
  documentType: string;
};

type Paged<T> = { items: T[]; page: number; pageSize: number; total: number };

function post<T>(path: string, body?: unknown): Promise<GatewayResult<T>> {
  return gatewayJson<T>(path, {
    method: 'POST',
    body: body === undefined ? undefined : JSON.stringify(body),
  });
}

export function lookupBarcode(code: string): Promise<GatewayResult<BarcodeLookup>> {
  return gatewayJson<BarcodeLookup>(
    `/catalog/api/skus/lookup?code=${encodeURIComponent(code)}`,
  );
}

export function listHandheldTasks(
  storeId: string,
): Promise<GatewayResult<Paged<HandheldTask>>> {
  return gatewayJson<Paged<HandheldTask>>(
    `/pos/api/handheld/tasks?storeId=${encodeURIComponent(storeId)}&page=1&pageSize=50`,
  );
}

export function claimHandheldTask(
  id: string,
  deviceId: string | null,
): Promise<GatewayResult<HandheldTask>> {
  return post<HandheldTask>(`/pos/api/handheld/tasks/${id}/claim`, { deviceId });
}

export function reportHandheldProgress(
  id: string,
  scannedLines: number,
  scannedQty: number,
): Promise<GatewayResult<HandheldTask>> {
  return post<HandheldTask>(`/pos/api/handheld/tasks/${id}/progress`, {
    scannedLines,
    scannedQty,
  });
}

export function completeHandheldTask(
  id: string,
  note: string | null,
): Promise<GatewayResult<HandheldTask>> {
  return post<HandheldTask>(`/pos/api/handheld/tasks/${id}/complete`, { note });
}

export function priceCheck(
  skuId: string,
  storeId: string,
): Promise<GatewayResult<PriceCheck>> {
  return gatewayJson<PriceCheck>(
    `/pos/api/handheld/price-check?skuId=${encodeURIComponent(skuId)}&storeId=${encodeURIComponent(storeId)}`,
  );
}

export function listLabelJobs(
  storeId: string,
): Promise<GatewayResult<Paged<LabelPrintJob>>> {
  return gatewayJson<Paged<LabelPrintJob>>(
    `/pos/api/handheld/labels?storeId=${encodeURIComponent(storeId)}&page=1&pageSize=50`,
  );
}

export function queueLabelJob(input: {
  storeId: string;
  deviceId: string | null;
  template: string;
  payload: string;
  renderedPayload: string | null;
  copies: number;
}): Promise<GatewayResult<LabelPrintJob>> {
  return post<LabelPrintJob>('/pos/api/handheld/labels', input);
}

export function markLabelPrinted(id: string): Promise<GatewayResult<LabelPrintJob>> {
  return post<LabelPrintJob>(`/pos/api/handheld/labels/${id}/printed`);
}

export function markLabelFailed(
  id: string,
  reason: string,
): Promise<GatewayResult<LabelPrintJob>> {
  return post<LabelPrintJob>(`/pos/api/handheld/labels/${id}/failed`, { reason });
}

export function reprintLabel(id: string): Promise<GatewayResult<LabelPrintJob>> {
  return post<LabelPrintJob>(`/pos/api/handheld/labels/${id}/reprint`);
}

export function scanDeduct(input: {
  skuId: string;
  storeId: string;
  qty: number;
  idempotencyKey: string;
  batchId: string | null;
  deviceId: string | null;
  reference: string | null;
}): Promise<GatewayResult<ScanDeductResult>> {
  return post<ScanDeductResult>('/inventory/api/stock/scan-deduct', input);
}

export function createBatch(input: {
  skuId: string;
  batchCode: string;
  manufacturingDate: string | null;
  expiryDate: string | null;
}): Promise<GatewayResult<{ id: string; batchCode: string; expiryDate: string | null }>> {
  return post('/inventory/api/batches', input);
}

export function scanPick(input: {
  pickId: string;
  skuId: string;
  qty: number;
  locationId: string | null;
  locationCode: string | null;
  qtyOrdered: number | null;
  cartonCode: string | null;
  expectedSkuId: string | null;
}): Promise<
  GatewayResult<{
    line: { qtyPicked: number; cartonCode: string | null };
    isShortPick: boolean;
    shortPickPrompt: string | null;
  }>
> {
  const { pickId, ...body } = input;
  return post(`/warehouse/api/picks/${pickId}/scan`, body);
}

export function dispatchTransfer(input: {
  transferId: string;
  scannedLines: { skuId: string; qty: number }[];
}): Promise<GatewayResult<{ id: string; status: string }>> {
  return post(`/warehouse/api/stock-transfers/${input.transferId}/dispatch`, {
    scannedLines: input.scannedLines,
  });
}

// ---- Slice B: create / cancel / release handheld tasks ----
// Create+cancel need pos.handheld.manage; release pos.handheld.read
// (claimant or manager, enforced by POS).
export function createHandheldTask(input: {
  storeId: string; deviceId: string | null; operatorId: string | null;
  taskType: string; title: string; reference: string | null; expectedLines: number;
}): Promise<GatewayResult<HandheldTask>> {
  return post<HandheldTask>('/pos/api/handheld/tasks', input);
}
export function cancelHandheldTask(id: string, note: string | null): Promise<GatewayResult<HandheldTask>> {
  return post<HandheldTask>(`/pos/api/handheld/tasks/${id}/cancel`, { note });
}
export function releaseHandheldTask(id: string, note: string | null): Promise<GatewayResult<HandheldTask>> {
  return post<HandheldTask>(`/pos/api/handheld/tasks/${id}/release`, { note });
}
