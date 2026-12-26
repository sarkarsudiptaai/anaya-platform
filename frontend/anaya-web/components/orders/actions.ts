// Server actions for Orders & delivery (Slice 9). Token stays server-side;
// backend errors (status gates, maker-checker, POD evidence) surface as-is.
'use server';

import { revalidatePath } from 'next/cache';

import {
  addOrderLine, approveSettlement, assignRider, confirmPickup, createOrder,
  getOrder, getOrderLines, initiateRto, issuePodOtp, markDeliveryDelivered,
  markDeliveryFailed, orderLifecycle, outForDelivery, receiveRto,
  recordCodCollection, removeOrderLine,
} from '@/lib/orders-api';
import type { OrderAction, OrderLine, OrderSummary } from '@/lib/orders-shared';

export type OrdersActionResult = {
  ok: boolean; error?: string; note?: string;
  order?: OrderSummary; lines?: OrderLine[]; linesError?: string;
  otp?: string; otpExpiresAt?: string;
};

function done(
  result: { ok: boolean; error?: string }, note?: string,
): OrdersActionResult {
  if (result.ok) revalidatePath('/app/orders');
  return { ok: result.ok, error: result.error, note };
}

export async function orderDetailAction(id: string): Promise<OrdersActionResult> {
  const [order, lines] = await Promise.all([getOrder(id), getOrderLines(id)]);
  if (!order.live || !order.data) {
    return {
      ok: false,
      error: order.kind === 'forbidden'
        ? 'You do not have permission to view this order (orders.read).'
        : order.kind === 'not-found' ? 'Order not found.'
        : 'Could not read the order — backend unreachable or error.',
    };
  }
  return {
    ok: true, order: order.data,
    lines: lines.live && lines.data ? lines.data.items : [],
    linesError: lines.live ? undefined
      : lines.kind === 'forbidden'
        ? 'You do not have permission to view order lines (orders.read).'
        : 'Order lines could not be loaded.',
  };
}

export async function createOrderAction(input: {
  orderNumber: string; channelId: string; customerId: string;
  storeId: string; orderDate: string; idempotencyKey: string;
  line?: { skuId: string; qtyOrdered: number; unitPrice: number };
}): Promise<OrdersActionResult> {
  if (!input.orderNumber.trim()) return { ok: false, error: 'Order number is required.' };
  if (!input.channelId) return { ok: false, error: 'Pick a channel — the backend requires one.' };
  if (!input.orderDate) return { ok: false, error: 'Order date is required.' };
  const created = await createOrder({
    orderNumber: input.orderNumber.trim(),
    channelId: input.channelId,
    customerId: input.customerId || null,
    storeId: input.storeId || null,
    orderDate: input.orderDate,
    idempotencyKey: input.idempotencyKey,
  });
  if (!created.ok || !created.data) return done(created);
  const order = created.data;
  if (input.line?.skuId) {
    if (!(input.line.qtyOrdered > 0)) {
      return {
        ok: false, order,
        error: `Order ${order.orderNumber} was created as DRAFT, but the line quantity must be above zero — add the line from the order detail.`,
      };
    }
    const line = await addOrderLine(order.id, {
      skuId: input.line.skuId, qtyOrdered: input.line.qtyOrdered,
      unitPrice: input.line.unitPrice, taxRatePercent: null, hsnCode: null,
    });
    if (!line.ok) {
      revalidatePath('/app/orders');
      return {
        ok: false, order,
        error: `Order ${order.orderNumber} was created as DRAFT, but its first line failed: ${line.error ?? 'unknown error'}`,
      };
    }
  }
  revalidatePath('/app/orders');
  return { ok: true, order, note: `Order ${order.orderNumber} created (DRAFT).` };
}

export async function addLineAction(orderId: string, input: {
  skuId: string; qtyOrdered: number; unitPrice: number;
  taxRatePercent: string; hsnCode: string;
}) {
  if (!input.skuId) return { ok: false, error: 'Pick a SKU for the line.' };
  if (!(input.qtyOrdered > 0)) return { ok: false, error: 'Quantity must be above zero.' };
  if (!(input.unitPrice >= 0)) return { ok: false, error: 'Unit price cannot be negative.' };
  return done(await addOrderLine(orderId, {
    skuId: input.skuId, qtyOrdered: input.qtyOrdered,
    unitPrice: input.unitPrice,
    taxRatePercent: input.taxRatePercent.trim() === ''
      ? null : Number(input.taxRatePercent),
    hsnCode: input.hsnCode.trim() || null,
  }), 'Line added — order total re-derived by the backend.');
}

export async function removeLineAction(orderId: string, lineId: string) {
  return done(await removeOrderLine(orderId, lineId), 'Line removed.');
}

const ACTION_NOTES: Record<OrderAction, string> = {
  confirm: 'Order confirmed.', allocate: 'Order allocated.',
  picked: 'Order marked picked.', packed: 'Order marked packed.',
  dispatched: 'Order marked dispatched.', delivered: 'Order marked delivered.',
  close: 'Order closed.', cancel: 'Order cancelled.',
};

export async function orderLifecycleAction(id: string, action: OrderAction) {
  const result = await orderLifecycle(id, action);
  const base = done(result, ACTION_NOTES[action]);
  return { ...base, order: result.ok ? result.data ?? undefined : undefined };
}

export async function assignRiderAction(id: string, riderName: string, riderPhone: string) {
  if (!riderName.trim()) return { ok: false, error: 'Rider name is required.' };
  return done(await assignRider(id, riderName.trim(), riderPhone.trim() || null),
    'Rider assigned.');
}
export async function outForDeliveryAction(id: string) {
  return done(await outForDelivery(id), 'Out for delivery.');
}
export async function podOtpAction(id: string): Promise<OrdersActionResult> {
  const result = await issuePodOtp(id);
  if (!result.ok || !result.data) return done(result);
  revalidatePath('/app/orders');
  return {
    ok: true, otp: result.data.otp, otpExpiresAt: result.data.expiresAt,
    note: 'POD OTP issued — share it with the customer; it is asked for at delivery.',
  };
}
export async function deliveredAction(id: string, pod: {
  recipientName: string; otp: string; signatureRef: string; photoRef: string;
}) {
  if (!pod.recipientName.trim()) {
    return { ok: false, error: 'POD recipient name is required.' };
  }
  if (!pod.otp.trim() && !pod.signatureRef.trim() && !pod.photoRef.trim()) {
    return {
      ok: false,
      error: 'POD evidence required: verified OTP, signature reference or photo reference.',
    };
  }
  return done(await markDeliveryDelivered(id, {
    recipientName: pod.recipientName.trim(),
    otp: pod.otp.trim() || null,
    signatureRef: pod.signatureRef.trim() || null,
    photoRef: pod.photoRef.trim() || null,
  }), 'Delivery marked delivered with POD.');
}
export async function failedAction(id: string, reason: string) {
  if (!reason.trim()) return { ok: false, error: 'A failure reason is required.' };
  return done(await markDeliveryFailed(id, reason.trim()), 'Delivery marked failed.');
}
export async function rtoAction(id: string, reason: string) {
  if (!reason.trim()) return { ok: false, error: 'An RTO reason is required.' };
  return done(await initiateRto(id, reason.trim()), 'RTO initiated.');
}
export async function rtoReceivedAction(id: string) {
  return done(await receiveRto(id), 'RTO received back.');
}
export async function codCollectionAction(id: string, amount: number,
  method: string, reference: string) {
  if (!(amount >= 0)) return { ok: false, error: 'Collected amount cannot be negative.' };
  if (!method.trim()) return { ok: false, error: 'Collection method is required.' };
  return done(await recordCodCollection(id, amount, method.trim(),
    reference.trim() || null), 'COD collection recorded.');
}
export async function approveSettlementAction(id: string) {
  return done(await approveSettlement(id),
    'Settlement approved (maker-checker: creator cannot approve their own).');
}
export async function confirmPickupAction(id: string) {
  return done(await confirmPickup(id), 'Pickup confirmed as picked up.');
}
