// Server actions for Slice 13 deterministic engines (Wave D). Token stays
// server-side. Every value sent to the backend is typed by the user in the
// form — no fabricated before/after, cost, actual or routing values, and
// no silent resets: edit forms are prefilled from the current row.
'use server';
import { revalidatePath } from 'next/cache';
import {
  activateBom, addBomLine, addCaseNote, addRouting, addSubcontractLeg,
  assignCase, caseAction, commitOtb, computeKpi, computeReplenishment,
  costVariance, createBom, createCalendar, createSchedule, createWorkCentre,
  createWorkOrder, decideExecution, evaluateDetection, executeExecution,
  listCaseNotes, proposeExecution, recomputeKpis, recordActual,
  recordProductionActual, releaseOtb, runDueSchedules, runForecast, runMrp,
  slaSweep, suggestionAction, upsertRule, workOrderAction,
} from '@/lib/engines-api';
import {
  futurePeriods, isGuid, parseBomLines, parseComponents, validateProposal,
  type CaseNote,
} from '@/lib/engines-shared';

export type EngineActionResult = {
  ok: boolean; error?: string; note?: string;
  /** e.g. created OTB commitment id, for the session commitments list. */
  id?: string;
};
function done(path: string, r: { ok: boolean; error?: string; data?: unknown },
  note?: string): EngineActionResult {
  if (r.ok) revalidatePath(path);
  const detail = r.data ? ` ${JSON.stringify(r.data)}` : '';
  const id = (r.data as { id?: unknown } | null)?.id;
  return {
    ok: r.ok, error: r.error,
    note: r.ok ? `${note ?? 'Done'}${detail}` : undefined,
    id: typeof id === 'string' ? id : undefined,
  };
}
const bad = (error: string): EngineActionResult => ({ ok: false, error });
function num(label: string, v: number, opts: { min?: number; gt?: number } = {}): string | null {
  if (!Number.isFinite(v)) return `${label} is required and must be a number.`;
  if (opts.gt !== undefined && !(v > opts.gt)) return `${label} must be > ${opts.gt}.`;
  if (opts.min !== undefined && v < opts.min) return `${label} must be >= ${opts.min}.`;
  return null;
}
function guid(label: string, v: string): string | null {
  return isGuid(v) ? null : `${label} must be a valid id (guid) — pick it from the list or paste the real id.`;
}

// ---------- Planning ----------
export async function calendarAction(code: string, granularity: string,
  startsOn: string, endsOn: string) {
  if (!code.trim() || !startsOn || !endsOn) return bad('Period code, start and end dates are required.');
  if (endsOn < startsOn) return bad('End date cannot be before start date.');
  return done('/app/planning', await createCalendar(
    { code: code.trim(), granularity, startsOn, endsOn }), 'Calendar period created');
}
export async function actualAction(skuId: string, storeId: string, period: string,
  source: string, qty: number, key: string) {
  const e = guid('SKU id', skuId) ?? guid('Store id', storeId) ?? num('Qty', qty);
  if (e) return bad(e);
  if (!period.trim() || !source.trim() || !key.trim())
    return bad('Period, source and source document key are required (key makes re-entry idempotent).');
  return done('/app/planning', await recordActual(
    { skuId, storeId, period: period.trim(), source: source.trim(), qty, sourceDocumentKey: key.trim() }),
    'Actual recorded');
}
export async function forecastAction(skuId: string, storeId: string, method: string,
  windowPeriods: number, alpha: number, seasonalFactor: number,
  trendDamping: number, horizon: number, fromPeriod: string) {
  const e = guid('SKU id', skuId) ?? guid('Store id', storeId)
    ?? num('Window periods', windowPeriods, { gt: 0 })
    ?? num('Alpha', alpha, { min: 0 }) ?? num('Seasonal factor', seasonalFactor)
    ?? num('Trend damping', trendDamping) ?? num('Horizon', horizon, { gt: 0 });
  if (e) return bad(e);
  const periods = futurePeriods(fromPeriod, horizon);
  if (periods.length !== horizon) return bad('From-period must be YYYY-MM so horizon periods can be named.');
  return done('/app/planning', await runForecast({
    skuId, storeId, method, windowPeriods, alpha, seasonalFactor,
    trendDamping, horizon, futurePeriods: periods,
  }), 'Forecast run');
}
export async function otbAction(otbBudgetId: string, purchaseOrderId: string,
  amount: number, mode: string) {
  const e = guid('OTB budget id', otbBudgetId) ?? guid('Purchase order id', purchaseOrderId)
    ?? num('Amount', amount, { gt: 0 });
  if (e) return bad(e);
  return done('/app/planning', await commitOtb(
    { otbBudgetId, purchaseOrderId, amount, mode }), 'OTB commitment recorded');
}
export async function releaseOtbAction(commitmentId: string) {
  const e = guid('Commitment id', commitmentId);
  if (e) return bad(e);
  return done('/app/planning', await releaseOtb(commitmentId), 'OTB commitment released');
}
export async function replenishmentAction(input: {
  skuId: string; storeId: string; forecastQtyPerPeriod: number;
  periodsInLeadTime: number; safetyStockQty: number; atpQty: number;
  inTransitQty: number; minQty: number; maxQty: number;
  presentationQty: number; sourceKind: string;
  supplierId: string; fromStoreId: string;
}) {
  const e = guid('SKU id', input.skuId) ?? guid('Store id', input.storeId)
    ?? num('Forecast qty/period', input.forecastQtyPerPeriod, { min: 0 })
    ?? num('Periods in lead time', input.periodsInLeadTime, { gt: 0 })
    ?? num('Safety stock', input.safetyStockQty, { min: 0 })
    ?? num('ATP qty (from Inventory)', input.atpQty, { min: 0 })
    ?? num('In-transit qty', input.inTransitQty, { min: 0 })
    ?? num('Min qty', input.minQty, { min: 0 }) ?? num('Max qty', input.maxQty, { min: 0 })
    ?? num('Presentation qty', input.presentationQty, { gt: 0 });
  if (e) return bad(e);
  if (input.supplierId && !isGuid(input.supplierId)) return bad('Supplier id must be a guid or empty.');
  if (input.fromStoreId && !isGuid(input.fromStoreId)) return bad('From-store id must be a guid or empty.');
  return done('/app/planning', await computeReplenishment({
    ...input,
    supplierId: input.supplierId || null, fromStoreId: input.fromStoreId || null,
  }), 'Replenishment computed (PENDING approval)');
}
export async function suggestionVerbAction(id: string, verb: string,
  linkedDocumentId?: string) {
  if (!['approve', 'reject', 'mark-ordered'].includes(verb)) return bad(`Unknown suggestion action ${verb}.`);
  if (linkedDocumentId && !isGuid(linkedDocumentId))
    return bad('Linked document id must be a guid or empty.');
  return done('/app/planning',
    await suggestionAction(id, verb, linkedDocumentId || null),
    verb === 'approve' ? 'Suggestion approved'
      : verb === 'reject' ? 'Suggestion rejected' : 'Suggestion marked ordered');
}

// ---------- Exceptions ----------
export async function ruleAction(code: string, kind: string, threshold: number,
  baseSeverity: string, slaHours: number, routeToUserId: string) {
  const e = num('Threshold', threshold, { min: 0 }) ?? num('SLA hours', slaHours, { gt: 0 });
  if (e) return bad(e);
  if (!code.trim()) return bad('Rule code is required.');
  if (routeToUserId && !isGuid(routeToUserId)) return bad('Route-to user id must be a guid or empty.');
  return done('/app/exceptions', await upsertRule({
    code: code.trim(), kind, threshold, baseSeverity, slaHours,
    routeToUserId: routeToUserId || null,
  }), 'Rule saved');
}
export async function evaluateAction(kind: string, entityType: string, entityId: string,
  value: number, detail: string, businessDate: string) {
  const e = guid('Entity id', entityId) ?? num('Observed value', value);
  if (e) return bad(e);
  if (!entityType.trim() || !detail.trim() || !businessDate)
    return bad('Entity type, detail and business date are required.');
  return done('/app/exceptions', await evaluateDetection({
    businessDate,
    observations: [{ kind, entityType: entityType.trim(), entityId, value, detail: detail.trim() }],
  }), 'Detection evaluated');
}
export async function slaSweepAction(autoCloseAfterDays: number) {
  const e = num('Auto-close after days', autoCloseAfterDays, { min: 0 });
  if (e) return bad(e);
  return done('/app/exceptions', await slaSweep(autoCloseAfterDays), 'SLA sweep');
}
export async function proposeAction(type: string, entityId: string,
  beforeJson: string, afterJson: string, explain: string) {
  const e = guid('Entity id', entityId);
  if (e) return bad(e);
  const v = validateProposal(beforeJson, afterJson, explain);
  if (v.error) return bad(v.error);
  // A human typing in this UI is sourceKind HUMAN — not a deterministic
  // rule and not an SLM agent. Maker-checker still applies.
  return done('/app/exceptions', await proposeExecution({
    recommendationId: null, type, entityId, sourceKind: 'HUMAN',
    beforeJson: beforeJson.trim(), afterJson: afterJson.trim(), explain: explain.trim(),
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
export async function caseVerbAction(id: string, verb: string, assignedTo?: string) {
  if (verb === 'assign') {
    const e = guid('Assignee user id', assignedTo ?? '');
    if (e) return bad(e);
    return done('/app/exceptions', await assignCase(id, assignedTo!), 'Case assigned');
  }
  if (!['start-investigation', 'resolve', 'close'].includes(verb))
    return bad(`Unknown case action ${verb}.`);
  return done('/app/exceptions', await caseAction(id, verb), `Case ${verb} done`);
}
export async function addCaseNoteAction(caseId: string, note: string) {
  if (!note.trim()) return bad('Note text is required.');
  return done('/app/exceptions', await addCaseNote(caseId, note.trim()), 'Note added');
}
export async function loadCaseNotesAction(caseId: string):
  Promise<{ ok: boolean; error?: string; notes: CaseNote[] }> {
  const r = await listCaseNotes(caseId);
  if (!r.live || !r.data)
    return { ok: false, notes: [], error: `Notes failed to load (${r.kind}${r.status ? ` ${r.status}` : ''}).` };
  return { ok: true, notes: r.data.items };
}

// ---------- Reporting ----------
export async function kpiComputeAction(kpiId: string, componentsText: string) {
  const { components, error } = parseComponents(componentsText);
  if (error) return bad(error);
  if (Object.keys(components).length === 0)
    return bad('Enter at least one component as name=value — missing inputs are named by the engine, never invented.');
  return done('/app/reporting', await computeKpi({ kpiId, components }), 'KPI computed');
}
export async function recomputeAction(period: string) {
  if (!period.trim()) return bad('Period is required.');
  return done('/app/reporting', await recomputeKpis(period.trim()), 'Recompute');
}
export async function scheduleAction(reportCode: string, cadence: string,
  recipientRole: string, channel: string, nextDueAt: string) {
  if (!reportCode.trim() || !recipientRole.trim() || !nextDueAt)
    return bad('Report code, recipient role and next-due date/time are required.');
  return done('/app/reporting', await createSchedule({
    reportCode: reportCode.trim(), cadence, recipientRole: recipientRole.trim(),
    channel, nextDueAt: new Date(nextDueAt).toISOString(),
  }), 'Schedule created (delivery intent only)');
}
export async function runDueAction() {
  return done('/app/reporting', await runDueSchedules(), 'Due schedules');
}

// ---------- Production ----------
export async function mrpAction(fgSkuId: string, demandQty: number, availableText: string) {
  const e = guid('FG SKU id', fgSkuId) ?? num('Demand qty', demandQty, { gt: 0 });
  if (e) return bad(e);
  let availableBySku: Record<string, number> | null = null;
  if (availableText.trim()) {
    const parsed = parseComponents(availableText);
    if (parsed.error) return bad(`Available-by-SKU: ${parsed.error}`);
    for (const k of Object.keys(parsed.components))
      if (!isGuid(k)) return bad(`Available-by-SKU key "${k}" must be a SKU id (guid).`);
    availableBySku = parsed.components;
  }
  return done('/app/production', await runMrp({ fgSkuId, demandQty, availableBySku }),
    'MRP explosion');
}
export async function createWorkOrderAction(input: {
  woNumber: string; bomId: string; fgSkuId: string; storeId: string;
  qtyPlanned: number; plannedStart: string; plannedEnd: string;
  idempotencyKey: string;
}) {
  const e = guid('BOM id', input.bomId) ?? guid('FG SKU id', input.fgSkuId)
    ?? guid('Store id', input.storeId) ?? num('Qty planned', input.qtyPlanned, { gt: 0 });
  if (e) return bad(e);
  if (!input.woNumber.trim() || !input.plannedStart)
    return bad('Work order number and planned start are required.');
  return done('/app/production', await createWorkOrder({
    woNumber: input.woNumber.trim(), bomId: input.bomId, fgSkuId: input.fgSkuId,
    storeId: input.storeId, qtyPlanned: input.qtyPlanned,
    plannedStart: new Date(input.plannedStart).toISOString(),
    plannedEnd: input.plannedEnd ? new Date(input.plannedEnd).toISOString() : null,
    idempotencyKey: input.idempotencyKey.trim() || null,
  }), 'Work order created (DRAFT)');
}
export async function workOrderVerbAction(id: string, verb: string) {
  if (!['release', 'start', 'submit-for-qc', 'complete', 'close', 'cancel'].includes(verb))
    return bad(`Unknown work-order action ${verb}.`);
  return done('/app/production', await workOrderAction(id, verb),
    `Work order ${verb} done`);
}
export async function createBomAction(fgSkuId: string, version: number,
  effectiveFrom: string, linesText: string) {
  const e = guid('FG SKU id', fgSkuId) ?? num('Bill version', version, { gt: 0 });
  if (e) return bad(e);
  const parsed = parseBomLines(linesText);
  if (parsed.error) return bad(parsed.error);
  return done('/app/production', await createBom({
    fgSkuId, version, effectiveFrom: effectiveFrom || null, lines: parsed.lines,
  }), 'BOM created (DRAFT)');
}
export async function addBomLineAction(bomId: string, linesText: string) {
  const parsed = parseBomLines(linesText);
  if (parsed.error) return bad(parsed.error);
  if (parsed.lines.length !== 1) return bad('Enter exactly one line: rawSkuId, qtyPerUnit[, scrapPct].');
  return done('/app/production', await addBomLine(bomId, parsed.lines[0]), 'BOM line added');
}
export async function activateBomAction(id: string) {
  return done('/app/production', await activateBom(id), 'BOM activated');
}
export async function createWorkCentreAction(code: string, name: string,
  capacityPerDay: string) {
  if (!code.trim() || !name.trim()) return bad('Work centre code and name are required.');
  const cap = capacityPerDay.trim() === '' ? null : Number(capacityPerDay);
  if (cap !== null && (!Number.isFinite(cap) || cap < 0))
    return bad('Capacity per day must be a number >= 0, or empty.');
  return done('/app/production', await createWorkCentre({
    code: code.trim(), name: name.trim(), capacityPerDay: cap, calendarJson: null,
  }), 'Work centre created');
}
export async function routingAction(workOrderId: string, workCentreId: string,
  sequence: number, operationName: string, minutes: number) {
  const e = guid('Work order id', workOrderId) ?? guid('Work centre id', workCentreId)
    ?? num('Sequence', sequence, { gt: 0 }) ?? num('Standard minutes/unit', minutes, { min: 0 });
  if (e) return bad(e);
  if (!operationName.trim()) return bad('Operation name is required.');
  return done('/app/production', await addRouting({
    workOrderId, sequence, workCentreId,
    operationName: operationName.trim(), standardMinutesPerUnit: minutes,
  }), 'Routing operation added');
}
export async function subcontractLegAction(orderId: string, legKind: string,
  skuId: string, storeId: string, qty: number, challanNumber: string,
  jobWorkCharge: string, gstRatePct: string) {
  const e = guid('Subcontract order id', orderId) ?? guid('SKU id', skuId)
    ?? guid('Store id', storeId) ?? num('Qty', qty, { gt: 0 });
  if (e) return bad(e);
  const charge = jobWorkCharge.trim() === '' ? null : Number(jobWorkCharge);
  const gst = gstRatePct.trim() === '' ? null : Number(gstRatePct);
  if (charge !== null && !Number.isFinite(charge)) return bad('Job-work charge must be a number or empty.');
  if (gst !== null && !Number.isFinite(gst)) return bad('GST rate % must be a number or empty.');
  return done('/app/production', await addSubcontractLeg(orderId, {
    legKind, skuId, storeId, qty,
    challanNumber: challanNumber.trim() || null,
    jobWorkCharge: charge, gstRatePct: gst,
  }), 'Subcontract leg recorded (17.8 unconfirmed shape)');
}
export async function costVarianceAction(workOrderId: string, input: {
  stdMaterial: number; stdLabour: number; stdOverhead: number;
  actMaterial: number; actLabour: number; actOverhead: number;
  qtyProduced: number;
}) {
  const e = guid('Work order id', workOrderId)
    ?? num('Standard material', input.stdMaterial, { min: 0 })
    ?? num('Standard labour', input.stdLabour, { min: 0 })
    ?? num('Standard overhead', input.stdOverhead, { min: 0 })
    ?? num('Actual material', input.actMaterial, { min: 0 })
    ?? num('Actual labour', input.actLabour, { min: 0 })
    ?? num('Actual overhead', input.actOverhead, { min: 0 })
    ?? num('Qty produced', input.qtyProduced, { gt: 0 });
  if (e) return bad(e);
  return done('/app/production', await costVariance(workOrderId, input),
    'Cost variance computed from entered standard/actual values');
}
export async function productionActualAction(workOrderId: string, fgSkuId: string,
  period: string, qtyProduced: number, qtyScrapped: number, key: string) {
  const e = guid('Work order id', workOrderId) ?? guid('FG SKU id', fgSkuId)
    ?? num('Qty produced', qtyProduced, { min: 0 })
    ?? num('Qty scrapped', qtyScrapped, { min: 0 });
  if (e) return bad(e);
  if (!period.trim() || !key.trim())
    return bad('Period and source document key are required.');
  return done('/app/production', await recordProductionActual({
    workOrderId, fgSkuId, period: period.trim(), qtyProduced, qtyScrapped,
    sourceDocumentKey: key.trim(),
  }), 'Production actual recorded');
}
