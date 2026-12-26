// Server actions for customer/loyalty screens (Slice 10 Part B).
'use server';

import { revalidatePath } from 'next/cache';

import {
  activateCustomer, adjustPoints, campaignAction, createCampaign,
  createCustomerAddress, createSegment, deactivateCustomer,
  deleteCustomerAddress, enrollLoyalty, eraseCustomer, exportCustomer,
  getTillSummaryById, listCustomerAddresses, listLoyaltyTransactions,
  mergeCustomer, quickCreateCustomer, repayCredit, setConsent,
  setCreditLimit, setDefaultAddress, updateCustomer,
} from '@/lib/customer-api';
import {
  normalizePhone, type CustomerAddress, type LoyaltyTransaction,
  type TillSummary,
} from '@/lib/customer-shared';

export type CustomerActionResult = {
  ok: boolean; error?: string; summary?: TillSummary; exportJson?: string;
  addresses?: CustomerAddress[]; addressesError?: string;
  history?: LoyaltyTransaction[]; historyError?: string;
};

function done(result: { ok: boolean; error?: string }): CustomerActionResult {
  if (result.ok) revalidatePath('/app/customers');
  return { ok: result.ok, error: result.error };
}

export async function customerSummaryAction(
  customerId: string,
): Promise<CustomerActionResult> {
  const [result, addresses] = await Promise.all([
    getTillSummaryById(customerId), listCustomerAddresses(customerId),
  ]);
  if (!result.live || !result.data) {
    return {
      ok: false,
      error: result.kind === 'forbidden'
        ? 'You do not have permission to view this customer (customer.read).'
        : result.kind === 'not-found' ? 'Customer not found.'
        : 'Could not read the customer record — backend unreachable or error.',
    };
  }
  const accountId = result.data.loyaltyAccount?.id;
  const history = accountId ? await listLoyaltyTransactions(accountId) : null;
  return {
    ok: true, summary: result.data,
    addresses: addresses.live && addresses.data ? addresses.data.items : [],
    addressesError: addresses.live ? undefined
      : addresses.kind === 'forbidden'
        ? 'You do not have permission to view addresses (customer.read).'
        : 'Addresses could not be loaded.',
    history: history?.live && history.data ? history.data.items : [],
    historyError: !history || history.live ? undefined
      : history.kind === 'forbidden'
        ? 'You do not have permission to view loyalty history (customer.read).'
        : 'Loyalty history could not be loaded.',
  };
}

export async function updateCustomerAction(customerId: string, input: {
  fullName: string; phone: string; email: string; identityKeyType?: string;
}) {
  if (!input.fullName.trim()) return { ok: false, error: 'Name is required.' };
  const phone = normalizePhone(input.phone);
  if (!phone) {
    return { ok: false, error: 'Enter a valid 10-digit mobile number (phone is the identity key).' };
  }
  return done(await updateCustomer(customerId, {
    fullName: input.fullName.trim(), phone,
    email: input.email.trim() || null,
    identityKeyType: input.identityKeyType ?? 'PHONE',
  }));
}
export async function activateCustomerAction(customerId: string) {
  return done(await activateCustomer(customerId));
}
export async function deactivateCustomerAction(customerId: string) {
  return done(await deactivateCustomer(customerId));
}
export async function addAddressAction(customerId: string, input: {
  addressType: string; address: string; isDefault: boolean;
}) {
  if (!input.address.trim()) return { ok: false, error: 'Address text is required.' };
  return done(await createCustomerAddress(customerId, {
    addressType: input.addressType, address: input.address.trim(),
    isDefault: input.isDefault,
  }));
}
export async function setDefaultAddressAction(addressId: string) {
  return done(await setDefaultAddress(addressId));
}
export async function deleteAddressAction(addressId: string) {
  return done(await deleteCustomerAddress(addressId));
}
export async function enrollLoyaltyAction(customerId: string) {
  return done(await enrollLoyalty(customerId));
}
export async function adjustPointsAction(accountId: string,
  pointsDelta: number, reason: string) {
  if (!Number.isInteger(pointsDelta) || pointsDelta === 0) {
    return { ok: false, error: 'Enter a non-zero whole number of points (negative to deduct).' };
  }
  if (!reason.trim()) return { ok: false, error: 'A reason is required for a points adjustment.' };
  return done(await adjustPoints(accountId, pointsDelta, reason.trim(),
    `screen-adjust:${accountId}:${Date.now()}`));
}

export async function quickCreateAction(input: {
  phone: string; fullName?: string; marketingConsent: boolean;
}): Promise<CustomerActionResult> {
  const phone = normalizePhone(input.phone);
  if (!phone) return { ok: false, error: 'Enter a valid 10-digit mobile number.' };
  return done(await quickCreateCustomer({
    phone, fullName: input.fullName?.trim() || undefined,
    marketingConsent: input.marketingConsent, consentSource: 'CUSTOMERS_SCREEN',
  }));
}

export async function consentAction(customerId: string, consent: boolean) {
  return done(await setConsent(customerId, consent, 'CUSTOMERS_SCREEN'));
}
export async function creditLimitAction(customerId: string, limit: number) {
  return done(await setCreditLimit(customerId, limit, 'Set from customers screen'));
}
export async function repayAction(customerId: string, amount: number) {
  return done(await repayCredit(customerId, amount,
    `screen-repay:${customerId}:${Date.now()}`));
}
export async function mergeAction(loserId: string, survivorId: string,
  approverId: string, reason: string) {
  if (!survivorId.trim() || !approverId.trim() || !reason.trim()) {
    return { ok: false, error: 'Survivor, approver and reason are all required (maker-checker).' };
  }
  return done(await mergeCustomer(loserId, survivorId.trim(), approverId.trim(), reason.trim()));
}
export async function eraseAction(customerId: string, approverId: string, reason: string) {
  if (!approverId.trim() || !reason.trim()) {
    return { ok: false, error: 'Approver and reason are required (maker-checker).' };
  }
  return done(await eraseCustomer(customerId, approverId.trim(), reason.trim()));
}
export async function exportAction(customerId: string): Promise<CustomerActionResult> {
  const result = await exportCustomer(customerId);
  if (!result.live || !result.data) {
    return { ok: false, error: 'Export failed — permission or unreachable.' };
  }
  return { ok: true, exportJson: JSON.stringify(result.data, null, 2) };
}
export async function createSegmentAction(name: string, minPoints?: number) {
  return done(await createSegment(name, minPoints));
}
export async function createCampaignAction(input: {
  name: string; segmentId: string; couponValue: number; minBillAmount: number;
}) {
  return done(await createCampaign({ ...input, couponValueType: 'FLAT' }));
}
export async function campaignActionAction(
  campaignId: string, action: 'activate' | 'end' | 'issue-coupons',
) {
  return done(await campaignAction(campaignId, action));
}
