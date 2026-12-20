// Server actions for admin/domain-config screens (Slice 11, S-E11.16/17).
'use server';

import { revalidatePath } from 'next/cache';

import {
  allocateNumber, applyTemplate, computeTenantKpi, createApprovalChain,
  createAttribute, createHsnTenantRate, createNumberingSeries, createPricingRule,
  createTenantKpi, createWorkflow, decideApproval, generateFiscalPeriods,
  previewTax, quoteBasket, setPeriodStatus, upsertCalendar, upsertLabel,
  upsertReferenceCode, upsertSetting, upsertStockPolicy,
} from '@/lib/platform-api';
import type { PriceQuote, TaxPreview } from '@/lib/platform-shared';

export type AdminActionResult = {
  ok: boolean; error?: string; note?: string;
  quote?: PriceQuote; tax?: TaxPreview; numbers?: string[];
};

function done(result: { ok: boolean; error?: string }, note?: string): AdminActionResult {
  if (result.ok) revalidatePath('/app/admin');
  return { ok: result.ok, error: result.error, note };
}

export async function applyTemplateAction(code: string): Promise<AdminActionResult> {
  const result = await applyTemplate(code);
  return done(result, result.data?.summary);
}

export async function toggleFlagAction(key: string, on: boolean): Promise<AdminActionResult> {
  return done(await upsertSetting({
    key, category: 'FEATURES', valueType: 'BOOL', value: on ? 'true' : 'false',
    storeId: null, isFeatureFlag: true, description: null,
  }), `${key} ${on ? 'on' : 'off'}`);
}

export async function upsertSettingAction(input: {
  key: string; valueType: string; value: string;
}): Promise<AdminActionResult> {
  return done(await upsertSetting({
    key: input.key, category: 'GENERAL', valueType: input.valueType, value: input.value,
    storeId: null, isFeatureFlag: false, description: null,
  }));
}

export async function upsertLabelAction(labelKey: string, label: string): Promise<AdminActionResult> {
  return done(await upsertLabel({ labelKey, locale: 'en', label }));
}

export async function createSeriesAction(input: {
  documentType: string; prefix: string;
}): Promise<AdminActionResult> {
  return done(await createNumberingSeries({
    documentType: input.documentType, storeId: null, prefix: input.prefix, suffix: '',
    padding: 6, resetPolicy: 'FISCAL_YEAR', offlineBlockSize: 50, startAt: 1,
  }));
}

export async function allocateAction(documentType: string): Promise<AdminActionResult> {
  const result = await allocateNumber({ documentType, storeId: null, count: 1, purpose: 'ISSUE' });
  if (!result.ok) return { ok: false, error: result.error };
  revalidatePath('/app/admin');
  return { ok: true, numbers: result.data?.numbers ?? [] };
}

export async function createChainAction(input: {
  documentType: string; minAmount: number; mode: string;
}): Promise<AdminActionResult> {
  return done(await createApprovalChain({
    documentType: input.documentType, minAmount: input.minAmount, maxAmount: null,
    mode: input.mode, slaHours: 48,
    steps: [{ sequence: 1, roleCode: 'STORE_MANAGER', permissionCode: 'platform.approval.act' }],
  }));
}

export async function decideAction(id: string, decision: string): Promise<AdminActionResult> {
  return done(await decideApproval(id, decision), `Request ${decision === 'APPROVE' ? 'approved' : 'rejected'}`);
}

export async function createWorkflowAction(documentType: string, definitionJson: string): Promise<AdminActionResult> {
  return done(await createWorkflow({ documentType, definitionJson, activate: true }));
}

export async function upsertReferenceAction(listCode: string, code: string, label: string): Promise<AdminActionResult> {
  return done(await upsertReferenceCode({ listCode, code, label, sortOrder: 0 }));
}

export async function calendarAction(input: {
  fiscalYearStartMonth: number; currencyCode: string; periodLockDate: string | null;
}): Promise<AdminActionResult> {
  return done(await upsertCalendar({
    fiscalYearStartMonth: input.fiscalYearStartMonth, currencyCode: input.currencyCode,
    roundingPlaces: 2, roundingMode: 'HALF_UP', timeZoneId: 'Asia/Kolkata',
    languageCode: 'en', periodLockDate: input.periodLockDate,
  }));
}

export async function generatePeriodsAction(year: number): Promise<AdminActionResult> {
  return done(await generateFiscalPeriods(year), 'Fiscal periods generated');
}

export async function periodStatusAction(id: string, status: string): Promise<AdminActionResult> {
  return done(await setPeriodStatus(id, status));
}

export async function createAttributeAction(input: {
  entityType: string; code: string; label: string; dataType: string; isRequired: boolean;
}): Promise<AdminActionResult> {
  return done(await createAttribute({
    entityType: input.entityType, code: input.code, label: input.label,
    dataType: input.dataType, isRequired: input.isRequired, isSearchable: true,
    enumValues: null, sortOrder: 0,
  }));
}

export async function taxPreviewAction(hsnCode: string, amount: number, interState: boolean): Promise<AdminActionResult> {
  const result = await previewTax(hsnCode, amount, interState);
  if (!result.live || !result.data) return { ok: false, error: 'Tax preview failed — check the HSN master exists.' };
  return { ok: true, tax: result.data };
}

export async function hsnRateAction(input: {
  hsnCode: string; gstRate: number; effectiveFrom: string;
}): Promise<AdminActionResult> {
  return done(await createHsnTenantRate({
    hsnCode: input.hsnCode, gstRate: input.gstRate, cessRate: 0,
    effectiveFrom: input.effectiveFrom, effectiveTo: null, reason: 'Admin config',
  }));
}

export async function createPricingRuleAction(input: {
  code: string; ruleType: string; value: number; stackable: boolean; couponCode: string | null;
}): Promise<AdminActionResult> {
  return done(await createPricingRule({
    code: input.code, name: input.code, ruleType: input.ruleType, priority: 100,
    stackable: input.stackable, value: input.value, couponCode: input.couponCode, activate: true,
  }));
}

export async function quoteAction(input: {
  skuId: string; qty: number; unitPrice: number; couponCodes: string[];
}): Promise<AdminActionResult> {
  const result = await quoteBasket({
    lines: [{ skuId: input.skuId, categoryId: null, qty: input.qty, unitPrice: input.unitPrice }],
    couponCodes: input.couponCodes,
  });
  if (!result.ok) return { ok: false, error: result.error };
  return { ok: true, quote: result.data ?? undefined };
}

export async function stockPolicyAction(input: {
  pickPolicy: string; serialTracked: boolean;
}): Promise<AdminActionResult> {
  return done(await upsertStockPolicy({
    skuId: null, batchTracked: true, serialTracked: input.serialTracked,
    pickPolicy: input.pickPolicy, expiryAlertDays: 30, expiryBlockSale: true,
    recallTraceEnabled: true,
  }), 'Tenant stock policy saved');
}

export async function createKpiAction(input: {
  code: string; name: string; formula: string;
}): Promise<AdminActionResult> {
  return done(await createTenantKpi({
    code: input.code, name: input.name, formula: input.formula,
    dimensions: [], unit: null, exportSchedule: null,
  }));
}

export async function computeKpiAction(code: string, period: string): Promise<AdminActionResult> {
  const result = await computeTenantKpi(code, period);
  if (!result.live || !result.data) return { ok: false, error: 'KPI compute failed — component missing for that period?' };
  return { ok: true, note: `${code} ${period} = ${result.data.value}${result.data.unit ? ' ' + result.data.unit : ''}` };
}
