// Client-safe Orders/delivery types + status gating (Slice 9, E7).
// Status rules mirror the backend domain exactly (Order.cs / Delivery.cs /
// DeliveryCycle.cs + the staff CancelOrderCommand gate) — the services
// stay the authority and their errors surface unchanged.

export type OrderSummary = {
  id: string; orderNumber: string; channelId: string;
  b2bCustomerId: string | null; customerId: string | null;
  storeId: string | null; status: string; totalAmount: number;
  fulfilmentType: string; paymentMode: string; deliveryCharge: number;
  codFee: number; deliveryPincode: string | null;
  promiseDate: string | null; orderDate: string;
  createdAt: string; updatedAt: string; version: number;
};
export type OrderLine = {
  id: string; orderId: string; skuId: string; qtyOrdered: number;
  qtyAllocated: number; qtyFulfilled: number; unitPrice: number;
  lineTotal: number; taxRatePercent: number | null; hsnCode: string | null;
  qtyDelivered: number; qtyRefused: number; qtyDamaged: number;
  qtyBackordered: number;
};
export type DeliverySummary = {
  id: string; fulfilmentId: string; courier: string;
  trackingNumber: string | null; status: string; riderName: string | null;
  attemptCount: number; failureReason: string | null;
  podRecipientName: string | null; podOtpVerified: boolean;
  codAmountDue: number; deliveredAt: string | null;
};
export type CodCollection = {
  id: string; deliveryId: string; orderId: string; amountDue: number;
  amountCollected: number; status: string; method: string | null;
  reference: string | null; collectedAt: string | null;
};
export type CourierSettlement = {
  id: string; courier: string; remittanceReference: string;
  expectedAmount: number; remittedAmount: number; shortageAmount: number;
  courierChargePayable: number; status: string;
};
export type PickupRequest = {
  id: string; orderId: string; returnId: string | null;
  deliveryId: string | null; pickupType: string; status: string;
  courier: string | null; failureReason: string | null;
  pickedUpAt: string | null;
};
export type Channel = { id: string; code: string; name: string };
export type B2bCustomer = {
  id: string; code: string; legalName: string; status: string;
};

export const ORDER_STATUSES = [
  'DRAFT', 'CONFIRMED', 'ALLOCATED', 'PARTIALLY_ALLOCATED', 'PICKED',
  'PACKED', 'DISPATCHED', 'PARTIALLY_DELIVERED', 'DELIVERED', 'CLOSED',
  'CANCELLED',
] as const;
export const DELIVERY_STATUSES = [
  'CREATED', 'IN_TRANSIT', 'OUT_FOR_DELIVERY', 'PARTIALLY_DELIVERED',
  'DELIVERED', 'FAILED', 'RTO_INITIATED', 'RTO_RECEIVED',
] as const;

export type OrderAction =
  | 'confirm' | 'allocate' | 'picked' | 'packed' | 'dispatched'
  | 'delivered' | 'close' | 'cancel';

/** Lifecycle actions the backend accepts from each order status. */
export function orderActionsFor(status: string): OrderAction[] {
  switch (status) {
    case 'DRAFT': return ['confirm', 'cancel'];
    case 'CONFIRMED': return ['allocate', 'cancel'];
    case 'ALLOCATED': return ['picked', 'cancel'];
    // Staff cancel endpoint accepts DRAFT/CONFIRMED/ALLOCATED only, so a
    // PARTIALLY_ALLOCATED order shows no cancel here (backend would 400).
    case 'PARTIALLY_ALLOCATED': return ['allocate', 'picked'];
    case 'PICKED': return ['packed'];
    case 'PACKED': return ['dispatched'];
    case 'DISPATCHED': return ['delivered'];
    case 'PARTIALLY_DELIVERED': return ['delivered', 'close'];
    case 'DELIVERED': return ['close'];
    default: return [];
  }
}

export type DeliveryAction =
  | 'assign-rider' | 'out-for-delivery' | 'pod-otp' | 'delivered'
  | 'failed' | 'rto' | 'rto-received';

/** Delivery actions the backend accepts from each delivery status. */
export function deliveryActionsFor(status: string): DeliveryAction[] {
  const actions: DeliveryAction[] = [];
  if (!['DELIVERED', 'PARTIALLY_DELIVERED', 'RTO_RECEIVED'].includes(status)) {
    actions.push('assign-rider');
  }
  if (['CREATED', 'IN_TRANSIT', 'FAILED'].includes(status)) {
    actions.push('out-for-delivery');
  }
  if (['CREATED', 'IN_TRANSIT', 'OUT_FOR_DELIVERY'].includes(status)) {
    actions.push('pod-otp', 'failed');
  }
  if (['IN_TRANSIT', 'OUT_FOR_DELIVERY'].includes(status)) {
    actions.push('delivered');
  }
  if (['FAILED', 'PARTIALLY_DELIVERED'].includes(status)) actions.push('rto');
  if (status === 'RTO_INITIATED') actions.push('rto-received');
  return actions;
}

/** COD can be recorded only while the collection is DUE or SHORT. */
export function codRecordable(collection: CodCollection | undefined): boolean {
  return !!collection && (collection.status === 'DUE' || collection.status === 'SHORT');
}

/** Settlement approval: any status except already APPROVED (maker-checker
 * is enforced by the backend against the JWT actor). */
export function settlementApprovable(status: string): boolean {
  return status !== 'APPROVED';
}

export function pickupConfirmable(status: string): boolean {
  return status === 'SCHEDULED';
}

/** Permission check mirroring PermissionAuthorizationHandler: legacy
 * orders.write implies billing/delivery writes, never settlement. */
export function ordersCan(permissions: string[], permission: string): boolean {
  if (permissions.includes(permission)) return true;
  return permissions.includes('orders.write')
    && (permission === 'orders.billing.write'
      || permission === 'orders.delivery.write');
}

export type SectionError = { kind: string; status: number } | null;

/** Honest per-section message — forbidden is never masked as "empty" and
 * unreachable is never dressed up with demo figures. */
export function sectionErrorMessage(
  error: SectionError, what: string, permission?: string,
): string | null {
  if (!error) return null;
  switch (error.kind) {
    case 'forbidden':
      return `You do not have permission to view ${what}${permission ? ` (${permission})` : ''}.`;
    case 'unauthenticated':
      return `Sign in again to view ${what}.`;
    case 'unreachable':
      return `Backend unreachable — ${what} not shown rather than demo figures.`;
    case 'not-found':
      return `${what} not found.`;
    default:
      return `Could not load ${what} (services answered ${error.status}).`;
  }
}

/** Pure helper (unit-tested): COD still to collect across collections. */
export function codOutstanding(collections: CodCollection[]): number {
  return collections
    .filter((c) => c.status === 'DUE' || c.status === 'SHORT')
    .reduce((sum, c) => sum + Math.max(0, c.amountDue - c.amountCollected), 0);
}
