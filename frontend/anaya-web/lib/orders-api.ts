// Server-only typed client for Orders / delivery / POD / settlement
// (service 5009, Slice 9 E7), through the Gateway. Returns { live, data }
// and NEVER throws; pages show an honest unreachable state, no demo figures.
import 'server-only';

import { gatewayJson } from './gateway';
import type { ApiResult, Paged } from './api';

export type OrderSummary = {
  id: string; orderNumber: string; status: string; totalAmount: number;
  fulfilmentType: string; paymentMode: string; deliveryCharge: number;
  codFee: number; promiseDate: string | null; orderDate: string;
};
export type DeliverySummary = {
  id: string; fulfilmentId: string; courier: string;
  trackingNumber: string | null; status: string; riderName: string | null;
  attemptCount: number; failureReason: string | null;
  podRecipientName: string | null; codAmountDue: number;
  deliveredAt: string | null;
};
export type CodCollection = {
  id: string; deliveryId: string; orderId: string; amountDue: number;
  amountCollected: number; status: string; method: string | null;
};
export type CourierSettlement = {
  id: string; courier: string; remittanceReference: string;
  expectedAmount: number; remittedAmount: number; shortageAmount: number;
  courierChargePayable: number; status: string;
};
export type PickupRequest = {
  id: string; orderId: string; pickupType: string; status: string;
  courier: string | null; failureReason: string | null;
};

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

export function getOrders(page = 1, pageSize = 20, status?: string) {
  const q = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (status) q.set('status', status);
  return get<Paged<OrderSummary>>(`/orders/api/orders?${q.toString()}`);
}
export function getDeliveries(page = 1, pageSize = 20, status?: string) {
  const q = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (status) q.set('status', status);
  return get<Paged<DeliverySummary>>(`/orders/api/deliveries?${q.toString()}`);
}
export function getCodCollections(status?: string) {
  const q = status ? `?status=${encodeURIComponent(status)}` : '';
  return get<Paged<CodCollection>>(`/orders/api/settlements/cod-collections${q}`);
}
export function getSettlements() {
  return get<Paged<CourierSettlement>>(`/orders/api/settlements`);
}
export function getPickups(status?: string) {
  const q = status ? `?status=${encodeURIComponent(status)}` : '';
  return get<Paged<PickupRequest>>(`/orders/api/pickups${q}`);
}

/** Pure helper (unit-tested): COD still to collect across collections. */
export function codOutstanding(collections: CodCollection[]): number {
  return collections
    .filter((c) => c.status === 'DUE' || c.status === 'SHORT')
    .reduce((sum, c) => sum + Math.max(0, c.amountDue - c.amountCollected), 0);
}
