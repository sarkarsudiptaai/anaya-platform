// Server actions for customer/loyalty screens (Slice 10 Part B).
'use server';

import { revalidatePath } from 'next/cache';

import {
  campaignAction, createCampaign, createSegment, eraseCustomer,
  exportCustomer, getTillSummaryById, mergeCustomer, quickCreateCustomer,
  repayCredit, setConsent, setCreditLimit,
} from '@/lib/customer-api';
import { normalizePhone, type TillSummary } from '@/lib/customer-shared';

export type CustomerActionResult = {
  ok: boolean; error?: string; summary?: TillSummary; exportJson?: string;
};

function done(result: { ok: boolean; error?: string }): CustomerActionResult {
  if (result.ok) revalidatePath('/app/customers');
  return { ok: result.ok, error: result.error };
}

export async function customerSummaryAction(
  customerId: string,
): Promise<CustomerActionResult> {
  const result = await getTillSummaryById(customerId);
  if (!result.live || !result.data) {
    return { ok: false, error: 'Could not read the customer record.' };
  }
  return { ok: true, summary: result.data };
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
