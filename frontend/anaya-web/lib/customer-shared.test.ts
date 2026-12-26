import { describe, expect, it } from 'vitest';
import {
  campaignActionsFor, creditWithinLimit, customerActivatable,
  customerDeactivatable, customerEditable, maskPhone, maxRedeemablePoints,
  normalizePhone, parsePointsTenderReference, pointsTenderReference,
  pointsValueRupees, requiresCustomer,
} from './customer-shared';

describe('phone-first identity helpers', () => {
  it('normalises Indian mobile formats', () => {
    expect(normalizePhone('+91 98765 43210')).toBe('9876543210');
    expect(normalizePhone('09876543210')).toBe('9876543210');
    expect(normalizePhone('919876543210')).toBe('9876543210');
  });
  it('rejects invalid numbers fail-closed', () => {
    expect(normalizePhone('12345')).toBeNull();
    expect(normalizePhone('5876543210')).toBeNull();
    expect(normalizePhone('')).toBeNull();
  });
  it('masks phone for display/audit', () => {
    expect(maskPhone('9876543210')).toBe('******3210');
    expect(maskPhone(null)).toBe('—');
  });
});

describe('points and udhaar bounds', () => {
  it('values points and caps redemption by balance and bill', () => {
    expect(pointsValueRupees(320, 0.25)).toBe(80);
    expect(maxRedeemablePoints(320, 0.25, 50)).toBe(200);
    expect(maxRedeemablePoints(100, 0.25, 500)).toBe(100);
    expect(maxRedeemablePoints(0, 0.25, 500)).toBe(0);
  });
  it('credit only within available limit', () => {
    const credit = { id: 'c', customerId: 'x', creditLimit: 5000,
      balanceDue: 1200, availableCredit: 3800, status: 'ACTIVE' };
    expect(creditWithinLimit(credit, 3800)).toBe(true);
    expect(creditWithinLimit(credit, 3801)).toBe(false);
    expect(creditWithinLimit(null, 100)).toBe(false);
  });
  it('points tender reference round-trips and binds to the sale', () => {
    const saleId = '123e4567-e89b-12d3-a456-426614174000';
    expect(parsePointsTenderReference(pointsTenderReference(saleId, 100), saleId)).toBe(100);
    expect(parsePointsTenderReference('PTS:other:100', saleId)).toBeNull();
    expect(requiresCustomer('CREDIT')).toBe(true);
    expect(requiresCustomer('CASH')).toBe(false);
  });
});

describe('customer/campaign status gating mirrors the backend', () => {
  it('MERGED/ERASED customers are not editable or status-changeable', () => {
    expect(customerEditable('ACTIVE')).toBe(true);
    expect(customerEditable('MERGED')).toBe(false);
    expect(customerEditable('ERASED')).toBe(false);
    expect(customerActivatable('INACTIVE')).toBe(true);
    expect(customerActivatable('ACTIVE')).toBe(false);
    expect(customerDeactivatable('ACTIVE')).toBe(true);
    expect(customerDeactivatable('INACTIVE')).toBe(false);
  });
  it('campaign buttons follow DRAFT/ACTIVE/ENDED', () => {
    expect(campaignActionsFor('DRAFT')).toEqual(['activate', 'end']);
    expect(campaignActionsFor('ACTIVE')).toEqual(['issue-coupons', 'end']);
    expect(campaignActionsFor('ENDED')).toEqual([]);
  });
});
