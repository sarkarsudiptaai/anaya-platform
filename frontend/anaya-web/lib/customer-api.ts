// Server-only typed client for Customer/loyalty (service 5011, Slice 10)
// through the Gateway (/customer/*). Never throws; honest unreachable
// state, no demo figures. Types/helpers live in customer-shared.ts.
import 'server-only';

import { gatewayFetch, gatewayJson } from './gateway';
import type { ApiResult, Paged } from './api';
import type { MutationResult } from './pos-api';
import type {
  CreditAccount, Customer, CustomerAddress, LoyaltyAccount,
  LoyaltyTransaction, TillSummary,
} from './customer-shared';

export type {
  CreditAccount, Customer, CustomerAddress, LoyaltyAccount,
  LoyaltyTransaction, TillSummary,
} from './customer-shared';

export type Segment = {
  id: string; name: string; tier: string | null; minPoints: number | null;
  isActive: boolean; requireMarketingConsent: boolean;
};
export type Campaign = {
  id: string; name: string; segmentId: string; status: string;
  couponValueType: string; couponValue: number; minBillAmount: number;
  notificationIntent: string;
};
export type Coupon = {
  id: string; campaignId: string; customerId: string; code: string;
  valueType: string; value: number; status: string; validUntil: string;
};
export type CouponValidation = {
  code: string; valid: boolean; discountAmount: number;
  customerId: string; reason: string | null;
};
export type CreditAgeing = {
  customerId: string; balanceDue: number; notYetDue: number;
  overdue1To30: number; overdue31To60: number; overdue61To90: number;
  overdue90Plus: number; asOf: string;
};

async function get<T>(path: string): Promise<ApiResult<T>> {
  try {
    const result = await gatewayJson<T>(path);
    if (!result.ok || result.data === null)
      return { live: false, status: result.status, kind: result.kind, data: null };
    return { live: true, status: result.status, kind: 'live', data: result.data };
  } catch {
    return { live: false, status: 0, kind: 'unreachable', data: null };
  }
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
        : `The services answered ${res.status}.`),
    };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  return { ok: true, status: res.status, data: (await res.json()) as T };
}

const post = <T>(path: string, body?: unknown) =>
  mutate<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) });

export function listCustomers(search?: string, page = 1, pageSize = 20) {
  const q = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (search) q.set('search', search);
  return get<Paged<Customer>>(`/customer/api/customers?${q.toString()}`);
}
export function getTillSummaryByPhone(phone: string) {
  return get<TillSummary>(`/customer/api/customers/till-summary?phone=${encodeURIComponent(phone)}`);
}
export function getTillSummaryById(customerId: string) {
  return get<TillSummary>(`/customer/api/customers/${customerId}/till-summary`);
}
export function quickCreateCustomer(input: {
  phone: string; fullName?: string; marketingConsent: boolean; consentSource?: string;
}) {
  return post<Customer>('/customer/api/customers/quick-create', input);
}
export function setConsent(customerId: string, marketingConsent: boolean, source: string) {
  return post<Customer>(`/customer/api/customers/${customerId}/consent`,
    { marketingConsent, source });
}
export function mergeCustomer(loserId: string, survivorCustomerId: string,
  approverId: string, reason: string) {
  return post<Customer>(`/customer/api/customers/${loserId}/merge`,
    { survivorCustomerId, approverId, reason });
}
export function eraseCustomer(customerId: string, approverId: string, reason: string) {
  return post<Customer>(`/customer/api/customers/${customerId}/erase`,
    { approverId, reason });
}
export function exportCustomer(customerId: string) {
  return get<unknown>(`/customer/api/customers/${customerId}/export`);
}
export function redeemPoints(accountId: string, points: number, saleId: string,
  idempotencyKey: string) {
  return post<unknown>(`/customer/api/loyalty-accounts/${accountId}/redeem`,
    { points, saleId, idempotencyKey, reason: 'Till redemption' });
}
export function validateCoupon(code: string, billAmount: number,
  customerId: string, saleId?: string) {
  return post<CouponValidation>('/customer/api/coupons/validate',
    { code, billAmount, customerId, saleId: saleId ?? null });
}
export function redeemCoupon(code: string, billAmount: number,
  customerId: string, saleId: string) {
  return post<CouponValidation>('/customer/api/coupons/redeem',
    { code, billAmount, customerId, saleId });
}
export function getCreditAgeing(customerId: string) {
  return get<CreditAgeing>(`/customer/api/customers/${customerId}/credit/ageing`);
}
export function setCreditLimit(customerId: string, creditLimit: number, reason?: string) {
  return mutate<CreditAccount>(`/customer/api/customers/${customerId}/credit/limit`,
    { method: 'PUT', body: JSON.stringify({ creditLimit, reason: reason ?? null }) });
}
export function debitCredit(customerId: string, amount: number, saleId: string,
  dueDays: number, idempotencyKey: string) {
  return post<CreditAccount>(`/customer/api/customers/${customerId}/credit/debit`,
    { amount, saleId, dueDays, idempotencyKey, reason: 'Till udhaar sale' });
}
export function repayCredit(customerId: string, amount: number, idempotencyKey: string) {
  return post<CreditAccount>(`/customer/api/customers/${customerId}/credit/repay`,
    { amount, idempotencyKey, reason: 'Udhaar repayment' });
}
export function listSegments() {
  return get<Paged<Segment>>('/customer/api/customer-segments?page=1&pageSize=50');
}
export function createSegment(name: string, minPoints?: number) {
  return post<Segment>('/customer/api/customer-segments',
    { name, minPoints: minPoints ?? null, requireMarketingConsent: true });
}
export function listCampaigns() {
  return get<Paged<Campaign>>('/customer/api/campaigns?page=1&pageSize=50');
}
export function createCampaign(input: {
  name: string; segmentId: string; couponValueType: string;
  couponValue: number; minBillAmount: number;
}) {
  return post<Campaign>('/customer/api/campaigns', input);
}
export function campaignAction(campaignId: string, action: 'activate' | 'end' | 'issue-coupons') {
  return post<unknown>(`/customer/api/campaigns/${campaignId}/${action}`);
}
export function listCoupons(customerId?: string) {
  const q = customerId ? `?customerId=${customerId}&page=1&pageSize=50` : '?page=1&pageSize=50';
  return get<Paged<Coupon>>(`/customer/api/coupons${q}`);
}

// ---- Profile edit / status / addresses / loyalty (customer.write,
// customer.loyalty.adjust — legacy customer.write does NOT imply adjust) ----

export function updateCustomer(customerId: string, input: {
  fullName: string; phone: string; email: string | null;
  identityKeyType: string | null;
}) {
  return mutate<Customer>(`/customer/api/customers/${customerId}`,
    { method: 'PUT', body: JSON.stringify(input) });
}
export function activateCustomer(customerId: string) {
  return post<Customer>(`/customer/api/customers/${customerId}/activate`);
}
export function deactivateCustomer(customerId: string) {
  return post<Customer>(`/customer/api/customers/${customerId}/deactivate`);
}
export function listCustomerAddresses(customerId: string) {
  return get<Paged<CustomerAddress>>(
    `/customer/api/customers/${customerId}/addresses?page=1&pageSize=50`);
}
export function createCustomerAddress(customerId: string, input: {
  addressType: string; address: string; isDefault: boolean;
}) {
  return post<CustomerAddress>('/customer/api/customer-addresses',
    { customerId, ...input });
}
export function setDefaultAddress(addressId: string) {
  return post<CustomerAddress>(
    `/customer/api/customer-addresses/${addressId}/set-default`);
}
export function deleteCustomerAddress(addressId: string) {
  return mutate<null>(`/customer/api/customer-addresses/${addressId}`,
    { method: 'DELETE' });
}
export function enrollLoyalty(customerId: string) {
  return post<LoyaltyAccount>(
    `/customer/api/loyalty-accounts/${customerId}/enroll`);
}
export function adjustPoints(accountId: string, pointsDelta: number,
  reason: string, idempotencyKey: string) {
  return post<LoyaltyAccount>(
    `/customer/api/loyalty-accounts/${accountId}/adjust`,
    { pointsDelta, saleId: null, idempotencyKey, reason });
}
export function listLoyaltyTransactions(accountId: string) {
  return get<Paged<LoyaltyTransaction>>(
    `/customer/api/loyalty-accounts/${accountId}/transactions?page=1&pageSize=50`);
}
