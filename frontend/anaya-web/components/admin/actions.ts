// Server actions for admin/domain-config screens (Slice 11, S-E11.16/17).
// Every field sent is entered in the form (prefilled from the current row
// when editing) — no hardcoded resets of category, calendar, stock policy,
// HSN rate, chain steps, etc.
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
const bad = (error: string): AdminActionResult => ({ ok: false, error });
const optNum = (v: string): number | null | undefined =>
  v.trim() === '' ? null : Number.isFinite(Number(v)) ? Number(v) : undefined;

export async function applyTemplateAction(code: string): Promise<AdminActionResult> {
  const result = await applyTemplate(code);
  return done(result, result.data?.summary);
}

export async function toggleFlagAction(key: string, on: boolean,
  current?: { category: string; description: string | null; storeId: string | null },
): Promise<AdminActionResult> {
  // Preserve the flag's existing category/description/store — toggling must
  // not silently reset them.
  return done(await upsertSetting({
    key, category: current?.category ?? 'FEATURES', valueType: 'BOOL',
    value: on ? 'true' : 'false', storeId: current?.storeId ?? null,
    isFeatureFlag: true, description: current?.description ?? null,
  }), `${key} ${on ? 'on' : 'off'}`);
}

export async function upsertSettingAction(input: {
  key: string; category: string; valueType: string; value: string;
  storeId: string; isFeatureFlag: boolean; description: string;
}): Promise<AdminActionResult> {
  if (!input.key.trim()) return bad('Setting key is required.');
  return done(await upsertSetting({
    key: input.key.trim(), category: input.category.trim() || 'GENERAL',
    valueType: input.valueType, value: input.value,
    storeId: input.storeId.trim() || null,
    isFeatureFlag: input.isFeatureFlag,
    description: input.description.trim() || null,
  }), 'Setting saved');
}

export async function upsertLabelAction(labelKey: string, locale: string,
  label: string): Promise<AdminActionResult> {
  if (!labelKey.trim() || !label.trim()) return bad('Label key and value are required.');
  return done(await upsertLabel({
    labelKey: labelKey.trim(), locale: locale.trim() || 'en', label: label.trim(),
  }), 'Label saved');
}

export async function createSeriesAction(input: {
  documentType: string; storeId: string; prefix: string; suffix: string;
  padding: number; resetPolicy: string; offlineBlockSize: number; startAt: number;
}): Promise<AdminActionResult> {
  if (!input.documentType.trim()) return bad('Document type is required.');
  if (![input.padding, input.offlineBlockSize, input.startAt].every(Number.isFinite))
    return bad('Padding, offline block size and start-at must be numbers.');
  return done(await createNumberingSeries({
    documentType: input.documentType.trim(),
    storeId: input.storeId.trim() || null,
    prefix: input.prefix, suffix: input.suffix, padding: input.padding,
    resetPolicy: input.resetPolicy, offlineBlockSize: input.offlineBlockSize,
    startAt: input.startAt,
  }), 'Series created');
}

export async function allocateAction(documentType: string, count: number,
  purpose: string, storeId: string): Promise<AdminActionResult> {
  if (!Number.isFinite(count) || count < 1) return bad('Allocate count must be at least 1.');
  const result = await allocateNumber({
    documentType, storeId: storeId.trim() || null, count,
    purpose: purpose.trim() || 'ISSUE',
  });
  if (!result.ok) return { ok: false, error: result.error };
  revalidatePath('/app/admin');
  return { ok: true, numbers: result.data?.numbers ?? [] };
}

export async function createChainAction(input: {
  documentType: string; minAmount: number; maxAmount: string; mode: string;
  slaHours: number; stepsText: string;
}): Promise<AdminActionResult> {
  // Steps: one per line "roleCode" or "roleCode,permissionCode".
  const steps = input.stepsText.split('\n').map((l) => l.trim()).filter(Boolean)
    .map((line, i) => {
      const [roleCode, permissionCode] = line.split(',').map((s) => s?.trim());
      return {
        sequence: i + 1,
        roleCode: roleCode || null,
        permissionCode: permissionCode || null,
      };
    });
  if (steps.length === 0 || steps.some((s) => !s.roleCode && !s.permissionCode))
    return bad('Enter at least one approval step: roleCode[,permissionCode] per line.');
  const maxAmount = optNum(input.maxAmount);
  if (maxAmount === undefined) return bad('Max amount must be a number or empty.');
  if (!Number.isFinite(input.minAmount) || !Number.isFinite(input.slaHours))
    return bad('Min amount and SLA hours must be numbers.');
  return done(await createApprovalChain({
    documentType: input.documentType.trim(), minAmount: input.minAmount,
    maxAmount, mode: input.mode, slaHours: input.slaHours, steps,
  }), 'Chain created');
}

export async function decideAction(id: string, decision: string,
  reason: string): Promise<AdminActionResult> {
  return done(await decideApproval(id, decision, reason.trim() || undefined),
    `Request ${decision === 'APPROVE' ? 'approved' : 'rejected'}`);
}

export async function createWorkflowAction(documentType: string,
  definitionJson: string, activate: boolean): Promise<AdminActionResult> {
  if (!documentType.trim()) return bad('Workflow document type is required.');
  try { JSON.parse(definitionJson); } catch { return bad('Workflow definition is not valid JSON.'); }
  return done(await createWorkflow({
    documentType: documentType.trim(), definitionJson, activate,
  }), 'Workflow version created');
}

export async function upsertReferenceAction(listCode: string, code: string,
  label: string, sortOrder: number): Promise<AdminActionResult> {
  if (!listCode.trim() || !code.trim() || !label.trim())
    return bad('List code, code and label are required.');
  if (!Number.isFinite(sortOrder)) return bad('Sort order must be a number.');
  return done(await upsertReferenceCode({
    listCode: listCode.trim(), code: code.trim(), label: label.trim(), sortOrder,
  }), 'Reference code saved');
}

export async function calendarAction(input: {
  fiscalYearStartMonth: number; currencyCode: string; roundingPlaces: number;
  roundingMode: string; timeZoneId: string; languageCode: string;
  periodLockDate: string;
}): Promise<AdminActionResult> {
  if (!Number.isFinite(input.fiscalYearStartMonth)
    || input.fiscalYearStartMonth < 1 || input.fiscalYearStartMonth > 12)
    return bad('Fiscal year start month must be 1–12.');
  if (!Number.isFinite(input.roundingPlaces)) return bad('Rounding places must be a number.');
  return done(await upsertCalendar({
    fiscalYearStartMonth: input.fiscalYearStartMonth,
    currencyCode: input.currencyCode.trim() || 'INR',
    roundingPlaces: input.roundingPlaces,
    roundingMode: input.roundingMode,
    timeZoneId: input.timeZoneId.trim() || 'Asia/Kolkata',
    languageCode: input.languageCode.trim() || 'en',
    periodLockDate: input.periodLockDate || null,
  }), 'Calendar saved');
}

export async function generatePeriodsAction(year: number): Promise<AdminActionResult> {
  if (!Number.isFinite(year) || year < 2000 || year > 2100)
    return bad('Enter the fiscal year start year (e.g. 2026).');
  return done(await generateFiscalPeriods(year), 'Fiscal periods generated');
}

export async function periodStatusAction(id: string, status: string): Promise<AdminActionResult> {
  return done(await setPeriodStatus(id, status), `Period ${status.toLowerCase()}`);
}

export async function createAttributeAction(input: {
  entityType: string; code: string; label: string; dataType: string;
  isRequired: boolean; isSearchable: boolean; enumValuesText: string;
  sortOrder: number;
}): Promise<AdminActionResult> {
  if (!input.entityType.trim() || !input.code.trim() || !input.label.trim())
    return bad('Entity type, code and label are required.');
  const enumValues = input.enumValuesText.split(',').map((s) => s.trim()).filter(Boolean);
  if (input.dataType === 'ENUM' && enumValues.length === 0)
    return bad('ENUM attributes need enum values (comma-separated).');
  return done(await createAttribute({
    entityType: input.entityType.trim(), code: input.code.trim(),
    label: input.label.trim(), dataType: input.dataType,
    isRequired: input.isRequired, isSearchable: input.isSearchable,
    enumValues: enumValues.length ? enumValues : null,
    sortOrder: Number.isFinite(input.sortOrder) ? input.sortOrder : 0,
  }), 'Attribute defined');
}

export async function taxPreviewAction(hsnCode: string, amount: number,
  interState: boolean): Promise<AdminActionResult> {
  if (!Number.isFinite(amount)) return bad('Tax preview amount must be a number.');
  const result = await previewTax(hsnCode, amount, interState);
  if (!result.live || !result.data)
    return { ok: false, error: `Tax preview failed (${result.kind}${result.status ? ` ${result.status}` : ''}) — check the HSN master exists.` };
  return { ok: true, tax: result.data };
}

export async function hsnRateAction(input: {
  hsnCode: string; gstRate: number; cessRate: number;
  effectiveFrom: string; effectiveTo: string; reason: string;
}): Promise<AdminActionResult> {
  if (!input.hsnCode.trim() || !input.effectiveFrom)
    return bad('HSN code and effective-from date are required.');
  if (!Number.isFinite(input.gstRate) || !Number.isFinite(input.cessRate))
    return bad('GST and cess rates must be numbers (entered, not assumed).');
  return done(await createHsnTenantRate({
    hsnCode: input.hsnCode.trim(), gstRate: input.gstRate,
    cessRate: input.cessRate, effectiveFrom: input.effectiveFrom,
    effectiveTo: input.effectiveTo || null,
    reason: input.reason.trim() || null,
  }), 'Tenant HSN rate saved');
}

export async function createPricingRuleAction(input: {
  code: string; name: string; ruleType: string; priority: number;
  stackable: boolean; exclusivityGroup: string; skuId: string;
  categoryId: string; minQty: string; thresholdAmount: string; value: number;
  maxDiscountAmount: string; buyQty: string; getQty: string;
  couponCode: string; validFrom: string; validTo: string; activate: boolean;
}): Promise<AdminActionResult> {
  if (!input.code.trim() || !input.name.trim()) return bad('Rule code and name are required.');
  if (!Number.isFinite(input.value) || !Number.isFinite(input.priority))
    return bad('Rule value and priority must be numbers.');
  const nums = {
    minQty: optNum(input.minQty), thresholdAmount: optNum(input.thresholdAmount),
    maxDiscountAmount: optNum(input.maxDiscountAmount),
    buyQty: optNum(input.buyQty), getQty: optNum(input.getQty),
  };
  if (Object.values(nums).some((v) => v === undefined))
    return bad('Optional numeric rule fields must be numbers or empty.');
  return done(await createPricingRule({
    code: input.code.trim(), name: input.name.trim(), ruleType: input.ruleType,
    priority: input.priority, stackable: input.stackable,
    exclusivityGroup: input.exclusivityGroup.trim() || null,
    skuId: input.skuId.trim() || null, categoryId: input.categoryId.trim() || null,
    ...nums, value: input.value, bundleSkuIds: null,
    couponCode: input.couponCode.trim() || null,
    validFrom: input.validFrom ? new Date(input.validFrom).toISOString() : null,
    validTo: input.validTo ? new Date(input.validTo).toISOString() : null,
    activate: input.activate,
  }), 'Pricing rule created');
}

export async function quoteAction(input: {
  skuId: string; categoryId: string; qty: number; unitPrice: number;
  couponCodesText: string;
}): Promise<AdminActionResult> {
  if (!Number.isFinite(input.qty) || input.qty <= 0
    || !Number.isFinite(input.unitPrice))
    return bad('Quote qty (> 0) and unit price must be numbers.');
  const result = await quoteBasket({
    lines: [{
      skuId: input.skuId, categoryId: input.categoryId.trim() || null,
      qty: input.qty, unitPrice: input.unitPrice,
    }],
    couponCodes: input.couponCodesText.split(',').map((s) => s.trim()).filter(Boolean),
  });
  if (!result.ok) return { ok: false, error: result.error };
  return { ok: true, quote: result.data ?? undefined };
}

export async function stockPolicyAction(input: {
  skuId: string; batchTracked: boolean; serialTracked: boolean;
  pickPolicy: string; expiryAlertDays: number; expiryBlockSale: boolean;
  recallTraceEnabled: boolean;
}): Promise<AdminActionResult> {
  if (!Number.isFinite(input.expiryAlertDays) || input.expiryAlertDays < 0)
    return bad('Expiry alert days must be a number >= 0.');
  return done(await upsertStockPolicy({
    skuId: input.skuId.trim() || null,
    batchTracked: input.batchTracked, serialTracked: input.serialTracked,
    pickPolicy: input.pickPolicy, expiryAlertDays: input.expiryAlertDays,
    expiryBlockSale: input.expiryBlockSale,
    recallTraceEnabled: input.recallTraceEnabled,
  }), 'Stock policy saved');
}

export async function createKpiAction(input: {
  code: string; name: string; formula: string; dimensionsText: string;
  unit: string; exportSchedule: string;
}): Promise<AdminActionResult> {
  if (!input.code.trim() || !input.name.trim() || !input.formula.trim())
    return bad('KPI code, name and formula are required.');
  return done(await createTenantKpi({
    code: input.code.trim(), name: input.name.trim(), formula: input.formula.trim(),
    dimensions: input.dimensionsText.split(',').map((s) => s.trim()).filter(Boolean),
    unit: input.unit.trim() || null,
    exportSchedule: input.exportSchedule.trim() || null,
  }), 'KPI defined');
}

export async function computeKpiAction(code: string, period: string): Promise<AdminActionResult> {
  const result = await computeTenantKpi(code, period);
  if (!result.live || !result.data)
    return { ok: false, error: `KPI compute failed (${result.kind}${result.status ? ` ${result.status}` : ''}) — component missing for that period?` };
  return { ok: true, note: `${code} ${period} = ${result.data.value}${result.data.unit ? ' ' + result.data.unit : ''}` };
}
