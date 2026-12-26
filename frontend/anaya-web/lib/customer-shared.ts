// Client-safe customer/loyalty helpers (Slice 10 Part B, S-E13.5).
// Phone-first identity (D-3, frozen by Babi 2026-12-20): the normalised
// mobile number is the identity key. These helpers mirror the backend
// rules for friendly till messages — the services stay the authority.

export type Customer = {
  id: string; code: string; fullName: string; phone: string | null;
  email: string | null; identityKeyType?: string; status: string;
  marketingConsent: boolean;
  consentSource: string | null; mergedIntoCustomerId: string | null;
  lastPurchaseAt: string | null; createdAt: string;
};
export type CustomerAddress = {
  id: string; customerId: string; addressType: string; address: string;
  isDefault: boolean;
};
export type LoyaltyTransaction = {
  id: string; loyaltyAccountId: string; saleId: string | null;
  pointsDelta: number; txnType: string; createdAt: string;
  balanceAfter: number | null; reason: string | null;
};
export type LoyaltyAccount = {
  id: string; customerId: string; pointsBalance: number;
  tier: string | null; pointsDebt: number; lifetimeEarned: number;
};
export type CreditAccount = {
  id: string; customerId: string; creditLimit: number;
  balanceDue: number; availableCredit: number; status: string;
};
export type TillSummary = {
  customer: Customer;
  loyaltyAccount: LoyaltyAccount | null;
  pointValueRupees: number;
  creditAccount: CreditAccount | null;
};

/** Normalise an Indian mobile the way Customer does; null = invalid. */
export function normalizePhone(raw: string): string | null {
  let digits = raw.replace(/[^\d+]/g, '');
  if (digits.startsWith('+')) digits = digits.slice(1);
  if (digits.startsWith('0091')) digits = digits.slice(4);
  else if (digits.length === 12 && digits.startsWith('91')) digits = digits.slice(2);
  else if (digits.length === 11 && digits.startsWith('0')) digits = digits.slice(1);
  return /^[6-9]\d{9}$/.test(digits) ? digits : null;
}

export function maskPhone(phone: string | null): string {
  if (!phone) return '—';
  return phone.length >= 4 ? `******${phone.slice(-4)}` : phone;
}

/** Rupee value of points at the configured point value (2dp). */
export function pointsValueRupees(points: number, pointValue: number): number {
  if (points <= 0 || pointValue <= 0) return 0;
  return Math.round(points * pointValue * 100) / 100;
}

/** Most points redeemable against a bill: balance and bill both cap. */
export function maxRedeemablePoints(
  balance: number, pointValue: number, billRemaining: number,
): number {
  if (balance <= 0 || pointValue <= 0 || billRemaining <= 0) return 0;
  return Math.min(balance, Math.floor(billRemaining / pointValue));
}

export function udhaarAvailable(credit: CreditAccount | null): number {
  if (!credit || credit.status !== 'ACTIVE') return 0;
  return Math.max(0, credit.availableCredit);
}

export function creditWithinLimit(
  credit: CreditAccount | null, amount: number,
): boolean {
  return amount > 0 && amount <= udhaarAvailable(credit);
}

/** POINTS tender claim reference the POS completion reads back. */
export function pointsTenderReference(saleId: string, points: number): string {
  return `PTS:${saleId}:${points}`;
}

export function parsePointsTenderReference(
  reference: string | null, saleId: string,
): number | null {
  if (!reference) return null;
  const match = /^PTS:([0-9a-f-]{36}):(\d+)$/i.exec(reference.trim());
  if (!match || match[1].toLowerCase() !== saleId.toLowerCase()) return null;
  const points = Number(match[2]);
  return points > 0 ? points : null;
}

export const CUSTOMER_TENDER_METHODS = ['CREDIT', 'POINTS', 'COUPON'] as const;

export function requiresCustomer(method: string): boolean {
  return (CUSTOMER_TENDER_METHODS as readonly string[]).includes(method);
}

/** Status-gated customer actions mirroring Customer.cs: MERGED/ERASED
 * customers cannot be edited, activated or deactivated. */
export function customerEditable(status: string): boolean {
  return status !== 'MERGED' && status !== 'ERASED';
}
export function customerActivatable(status: string): boolean {
  return status === 'INACTIVE';
}
export function customerDeactivatable(status: string): boolean {
  return status === 'ACTIVE';
}

/** Campaign buttons mirroring Campaign.cs + IssueCoupons handler:
 * activate only from DRAFT, issue only from ACTIVE, end unless ENDED. */
export type CampaignAction = 'activate' | 'issue-coupons' | 'end';
export function campaignActionsFor(status: string): CampaignAction[] {
  switch (status) {
    case 'DRAFT': return ['activate', 'end'];
    case 'ACTIVE': return ['issue-coupons', 'end'];
    default: return [];
  }
}
