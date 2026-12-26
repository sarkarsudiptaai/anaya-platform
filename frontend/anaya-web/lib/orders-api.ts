// Server-only typed client for Orders / delivery / POD / settlement
// (service 5009, Slice 9 E7), through the Gateway. Reads return
// { live, kind, data } and NEVER throw; mutations return MutationResult
// with the backend's own error detail. No demo figures anywhere.
import 'server-only';

import { gatewayFetch, gatewayJson } from './gateway';
import type { ApiResult, Paged } from './api';
import type { MutationResult } from './pos-api';
import type {
  B2bCustomer, Channel, CodCollection, CourierSettlement, DeliverySummary,
  OrderAction, OrderLine, OrderSummary, PickupRequest,
} from './orders-shared';

export type {
  B2bCustomer, Channel, CodCollection, CourierSettlement, DeliverySummary,
  OrderLine, OrderSummary, PickupRequest,
} from './orders-shared';
export { codOutstanding } from './orders-shared';

async function get<T>(path: string): Promise<ApiResult<T>> {
  let result: Awaited<ReturnType<typeof gatewayJson<T>>>;
  try {
    result = await gatewayJson<T>(path);
  } catch {
    return { live: false, status: 0, kind: 'unreachable', data: null };
  }
  if (!result.ok || result.data === null)
    return { live: false, status: result.status, kind: result.kind, data: null };
  return { live: true, status: result.status, kind: 'live', data: result.data };
}

async function mutate<T>(path: string, init: RequestInit): Promise<MutationResult<T>> {
  let res: Response;
  try {
    res = await gatewayFetch(path, init);
  } catch {
    return { ok: false, status: 0, data: null, error: 'Could not reach the Anaya services.' };
  }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const body = (await res.json()) as { detail?: unknown; title?: unknown };
      if (typeof body.detail === 'string') detail = body.detail;
      else if (typeof body.title === 'string') detail = body.title;
    } catch { /* status message below */ }
    return {
      ok: false, status: res.status, data: null,
      error: detail ?? (res.status === 403
        ? 'You do not have permission for this step.'
        : res.status === 404 ? 'Not found.'
        : res.status === 409 ? 'Conflict — the record changed or already exists.'
        : `The services answered ${res.status}.`),
    };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  return { ok: true, status: res.status, data: (await res.json()) as T };
}

const post = <T>(path: string, body?: unknown) =>
  mutate<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) });

// ---- Orders ----
export function getOrders(page = 1, pageSize = 20, status?: string) {
  const q = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (status) q.set('status', status);
  return get<Paged<OrderSummary>>(`/orders/api/orders?${q.toString()}`);
}
export function getOrder(id: string) {
  return get<OrderSummary>(`/orders/api/orders/${id}`);
}
export function getOrderLines(id: string, page = 1, pageSize = 100) {
  return get<Paged<OrderLine>>(
    `/orders/api/orders/${id}/lines?page=${page}&pageSize=${pageSize}`);
}
export function createOrder(input: {
  orderNumber: string; channelId: string; customerId: string | null;
  storeId: string | null; orderDate: string; idempotencyKey: string;
}) {
  return post<OrderSummary>('/orders/api/orders', { ...input, b2bCustomerId: null });
}
export function addOrderLine(orderId: string, input: {
  skuId: string; qtyOrdered: number; unitPrice: number;
  taxRatePercent: number | null; hsnCode: string | null;
}) {
  return post<OrderLine>(`/orders/api/orders/${orderId}/lines`, input);
}
export function removeOrderLine(orderId: string, lineId: string) {
  return mutate<null>(`/orders/api/orders/${orderId}/lines/${lineId}`,
    { method: 'DELETE' });
}
export function orderLifecycle(id: string, action: OrderAction) {
  return post<OrderSummary>(`/orders/api/orders/${id}/${action}`);
}
export function listChannels() {
  return get<Paged<Channel>>('/orders/api/channels?page=1&pageSize=100');
}
export function listB2bCustomers() {
  return get<Paged<B2bCustomer>>('/orders/api/b2b-customers?page=1&pageSize=100');
}

// ---- Deliveries ----
export function getDeliveries(page = 1, pageSize = 20, status?: string) {
  const q = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (status) q.set('status', status);
  return get<Paged<DeliverySummary>>(`/orders/api/deliveries?${q.toString()}`);
}
export function assignRider(id: string, riderName: string, riderPhone: string | null) {
  return post<DeliverySummary>(`/orders/api/deliveries/${id}/assign-rider`,
    { riderId: null, riderName, riderPhone });
}
export function outForDelivery(id: string) {
  return post<DeliverySummary>(`/orders/api/deliveries/${id}/out-for-delivery`);
}
export function issuePodOtp(id: string) {
  return post<{ deliveryId: string; otp: string; expiresAt: string }>(
    `/orders/api/deliveries/${id}/pod-otp`);
}
export function markDeliveryDelivered(id: string, pod: {
  recipientName: string; otp: string | null;
  signatureRef: string | null; photoRef: string | null;
}) {
  return post<DeliverySummary>(`/orders/api/deliveries/${id}/delivered`, {
    ...pod, latitude: null, longitude: null, capturedAt: null,
    idempotencyKey: null, lines: null,
  });
}
export function markDeliveryFailed(id: string, reason: string) {
  return post<DeliverySummary>(`/orders/api/deliveries/${id}/failed`,
    { reason, nextAttemptAt: null });
}
export function initiateRto(id: string, reason: string) {
  return post<DeliverySummary>(`/orders/api/deliveries/${id}/rto`, { reason });
}
export function receiveRto(id: string) {
  return post<DeliverySummary>(`/orders/api/deliveries/${id}/rto-received`);
}
export function recordCodCollection(id: string, amount: number,
  method: string, reference: string | null) {
  return post<CodCollection>(`/orders/api/deliveries/${id}/cod-collection`,
    { amount, method, reference });
}

// ---- Settlement / pickups ----
export function getCodCollections(status?: string, page = 1, pageSize = 100) {
  const q = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (status) q.set('status', status);
  return get<Paged<CodCollection>>(`/orders/api/settlements/cod-collections?${q.toString()}`);
}
export function getSettlements(page = 1, pageSize = 50) {
  return get<Paged<CourierSettlement>>(
    `/orders/api/settlements?page=${page}&pageSize=${pageSize}`);
}
export function approveSettlement(id: string) {
  return post<CourierSettlement>(`/orders/api/settlements/${id}/approve`);
}
export function getPickups(status?: string, page = 1, pageSize = 50) {
  const q = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (status) q.set('status', status);
  return get<Paged<PickupRequest>>(`/orders/api/pickups?${q.toString()}`);
}
export function confirmPickup(id: string) {
  return post<PickupRequest>(`/orders/api/pickups/${id}/picked-up`);
}
