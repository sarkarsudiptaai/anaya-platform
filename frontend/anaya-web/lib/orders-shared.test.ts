import { describe, expect, it } from 'vitest';

import {
  codOutstanding, codRecordable, deliveryActionsFor, orderActionsFor,
  ordersCan, pickupConfirmable, sectionErrorMessage, settlementApprovable,
  type CodCollection,
} from './orders-shared';

const row = (status: string, due: number, collected: number): CodCollection => ({
  id: 'x', deliveryId: 'd', orderId: 'o', amountDue: due,
  amountCollected: collected, status, method: null, reference: null,
  collectedAt: null,
});

describe('codOutstanding', () => {
  it('sums DUE and SHORT balances only', () => {
    expect(codOutstanding([
      row('DUE', 182, 0), row('SHORT', 200, 150),
      row('COLLECTED', 99, 99), row('SETTLED', 66, 66),
    ])).toBe(232);
  });
  it('is zero when nothing is outstanding', () => {
    expect(codOutstanding([])).toBe(0);
  });
});

describe('orderActionsFor mirrors the backend lifecycle', () => {
  it('walks DRAFT to CLOSED', () => {
    expect(orderActionsFor('DRAFT')).toEqual(['confirm', 'cancel']);
    expect(orderActionsFor('CONFIRMED')).toEqual(['allocate', 'cancel']);
    expect(orderActionsFor('ALLOCATED')).toEqual(['picked', 'cancel']);
    expect(orderActionsFor('PICKED')).toEqual(['packed']);
    expect(orderActionsFor('PACKED')).toEqual(['dispatched']);
    expect(orderActionsFor('DISPATCHED')).toEqual(['delivered']);
    expect(orderActionsFor('DELIVERED')).toEqual(['close']);
    expect(orderActionsFor('CLOSED')).toEqual([]);
    expect(orderActionsFor('CANCELLED')).toEqual([]);
  });
  it('does not offer staff cancel for PARTIALLY_ALLOCATED', () => {
    expect(orderActionsFor('PARTIALLY_ALLOCATED')).toEqual(['allocate', 'picked']);
    expect(orderActionsFor('PARTIALLY_DELIVERED')).toEqual(['delivered', 'close']);
  });
});

describe('deliveryActionsFor mirrors Delivery.cs', () => {
  it('gates each action by status', () => {
    expect(deliveryActionsFor('CREATED')).toEqual(
      ['assign-rider', 'out-for-delivery', 'pod-otp', 'failed']);
    expect(deliveryActionsFor('OUT_FOR_DELIVERY')).toEqual(
      ['assign-rider', 'pod-otp', 'failed', 'delivered']);
    expect(deliveryActionsFor('FAILED')).toEqual(
      ['assign-rider', 'out-for-delivery', 'rto']);
    expect(deliveryActionsFor('RTO_INITIATED')).toEqual(
      ['assign-rider', 'rto-received']);
    expect(deliveryActionsFor('DELIVERED')).toEqual([]);
    expect(deliveryActionsFor('RTO_RECEIVED')).toEqual([]);
  });
});

describe('settlement / pickup / COD gates', () => {
  it('approves anything not already APPROVED', () => {
    expect(settlementApprovable('MATCHED')).toBe(true);
    expect(settlementApprovable('SHORTAGE')).toBe(true);
    expect(settlementApprovable('APPROVED')).toBe(false);
  });
  it('confirms only SCHEDULED pickups', () => {
    expect(pickupConfirmable('SCHEDULED')).toBe(true);
    expect(pickupConfirmable('PICKED_UP')).toBe(false);
  });
  it('records COD only while DUE or SHORT', () => {
    expect(codRecordable(row('DUE', 10, 0))).toBe(true);
    expect(codRecordable(row('SHORT', 10, 5))).toBe(true);
    expect(codRecordable(row('COLLECTED', 10, 10))).toBe(false);
    expect(codRecordable(undefined)).toBe(false);
  });
});

describe('ordersCan mirrors legacy implication', () => {
  it('orders.write implies delivery/billing, never settlement', () => {
    expect(ordersCan(['orders.write'], 'orders.delivery.write')).toBe(true);
    expect(ordersCan(['orders.write'], 'orders.billing.write')).toBe(true);
    expect(ordersCan(['orders.write'], 'orders.settlement.write')).toBe(false);
    expect(ordersCan(['orders.write'], 'orders.settlement.approve')).toBe(false);
    expect(ordersCan(['orders.settlement.approve'],
      'orders.settlement.approve')).toBe(true);
  });
});

describe('sectionErrorMessage never masks forbidden as empty', () => {
  it('names the permission on 403', () => {
    expect(sectionErrorMessage(
      { kind: 'forbidden', status: 403 }, 'orders', 'orders.read'))
      .toContain('orders.read');
  });
  it('is null when live', () => {
    expect(sectionErrorMessage(null, 'orders')).toBeNull();
  });
});
