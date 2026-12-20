// Server actions for Slice 13 deterministic engines (Wave D). Token stays server-side.
'use server';
import { revalidatePath } from 'next/cache';
import {
  addRouting, addSubcontractLeg, commitOtb, computeKpi, computeReplenishment,
  costVariance, createCalendar, createSchedule, decideExecution,
  evaluateDetection, executeExecution, proposeExecution, recomputeKpis,
  recordActual, recordProductionActual, runDueSchedules, runForecast, runMrp,
  slaSweep, upsertRule,
} from '@/lib/engines-api';
import { futurePeriods, parseComponents } from '@/lib/engines-shared';

export type EngineActionResult = { ok: boolean; error?: string; note?: string };
function done(path: string, r: { ok: boolean; error?: string; data?: unknown },
  note?: string): EngineActionResult {
  if (r.ok) revalidatePath(path);
  const detail = r.data ? ` ${JSON.stringify(r.data)}` : '';
  return { ok: r.ok, error: r.error, note: r.ok ? `${note ?? 'Done'}${detail}` : undefined };
}

// Planning
export async function calendarAction(code: string, startsOn: string, endsOn: string) {
  return done('/app/planning', await createCalendar(
    { code, granularity: 'MONTH', startsOn, endsOn }), 'Calendar period created');
}
export async function actualAction(skuId: string, storeId: string, period: string,
  source: string, qty: number, key: string) {
  return done('/app/planning', await recordActual(
    { skuId, storeId, period, source, qty, sourceDocumentKey: key }), 'Actual recorded');
}
export async function forecastAction(skuId: string, storeId: string, method: string,
  windowPeriods: number, seasonalFactor: number, horizon: number, fromPeriod: string) {
  return done('/app/planning', await runForecast({
    skuId, storeId, method, windowPeriods, alpha: 0.3, seasonalFactor,
    trendDamping: 1, horizon, futurePeriods: futurePeriods(fromPeriod, horizon),
  }), 'Forecast run');
}
export async function otbAction(otbBudgetId: string, purchaseOrderId: string,
  amount: number, mode: string) {
  return done('/app/planning', await commitOtb(
    { otbBudgetId, purchaseOrderId, amount, mode }), 'OTB commitment');
}
export async function replenishmentAction(skuId: string, storeId: string,
  forecastQtyPerPeriod: number, atpQty: number, inTransitQty: number) {
  return done('/app/planning', await computeReplenishment({
    skuId, storeId, forecastQtyPerPeriod, periodsInLeadTime: 1, safetyStockQty: 0,
    atpQty, inTransitQty, minQty: 0, maxQty: 0, presentationQty: 1,
    sourceKind: 'PO', supplierId: null, fromStoreId: null,
  }), 'Replenishment computed (PENDING approval)');
}

// Exceptions
export async function ruleAction(code: string, kind: string, threshold: number,
  baseSeverity: string, slaHours: number) {
  return done('/app/exceptions', await upsertRule(
    { code, kind, threshold, baseSeverity, slaHours, routeToUserId: null }), 'Rule saved');
}
export async function evaluateAction(kind: string, entityType: string, entityId: string,
  value: number, detail: string) {
  const businessDate = new Date().toISOString().slice(0, 10);
  return done('/app/exceptions', await evaluateDetection({
    businessDate, observations: [{ kind, entityType, entityId, value, detail }],
  }), 'Detection evaluated');
}
export async function slaSweepAction() {
  return done('/app/exceptions', await slaSweep(), 'SLA sweep');
}
export async function proposeAction(type: string, entityId: string,
  beforeJson: string, afterJson: string, explain: string) {
  return done('/app/exceptions', await proposeExecution({
    recommendationId: null, type, entityId, sourceKind: 'DETERMINISTIC_RULE',
    beforeJson, afterJson, explain,
  }), 'Proposed (needs checker approval)');
}
export async function decideAction(id: string, approve: boolean) {
  return done('/app/exceptions', await decideExecution(id, approve),
    approve ? 'Approved' : 'Rejected');
}
export async function executeAction(id: string, rollback: boolean) {
  return done('/app/exceptions', await executeExecution(id, rollback),
    rollback ? 'Rollback instructed' : 'Execution instructed');
}

// Reporting
export async function kpiComputeAction(kpiId: string, componentsText: string) {
  const { components, error } = parseComponents(componentsText);
  if (error) return { ok: false, error };
  return done('/app/reporting', await computeKpi({ kpiId, components }), 'KPI computed');
}
export async function recomputeAction(period: string) {
  return done('/app/reporting', await recomputeKpis(period), 'Recompute');
}
export async function scheduleAction(reportCode: string, cadence: string,
  recipientRole: string) {
  return done('/app/reporting', await createSchedule({
    reportCode, cadence, recipientRole, channel: 'EMAIL',
    nextDueAt: new Date().toISOString(),
  }), 'Schedule created (delivery intent only)');
}
export async function runDueAction() {
  return done('/app/reporting', await runDueSchedules(), 'Due schedules');
}

// Production
export async function mrpAction(fgSkuId: string, demandQty: number) {
  return done('/app/production', await runMrp(
    { fgSkuId, demandQty, availableBySku: null }), 'MRP explosion');
}
export async function routingAction(workOrderId: string, workCentreId: string,
  operationName: string, minutes: number) {
  return done('/app/production', await addRouting({
    workOrderId, sequence: 1, workCentreId, operationName,
    standardMinutesPerUnit: minutes,
  }), 'Routing operation added');
}
export async function subcontractLegAction(orderId: string, legKind: string,
  skuId: string, storeId: string, qty: number, challanNumber: string) {
  return done('/app/production', await addSubcontractLeg(orderId, {
    legKind, skuId, storeId, qty, challanNumber: challanNumber || null,
    jobWorkCharge: null, gstRatePct: null,
  }), 'Subcontract leg recorded (17.8 unconfirmed shape)');
}
export async function costVarianceAction(workOrderId: string, stdMaterial: number,
  actMaterial: number, qtyProduced: number) {
  return done('/app/production', await costVariance(workOrderId, {
    stdMaterial, stdLabour: 0, stdOverhead: 0, actMaterial, actLabour: 0,
    actOverhead: 0, qtyProduced,
  }), 'Cost variance computed');
}
export async function productionActualAction(workOrderId: string, fgSkuId: string,
  period: string, qtyProduced: number, key: string) {
  return done('/app/production', await recordProductionActual({
    workOrderId, fgSkuId, period, qtyProduced, qtyScrapped: 0, sourceDocumentKey: key,
  }), 'Production actual recorded');
}
