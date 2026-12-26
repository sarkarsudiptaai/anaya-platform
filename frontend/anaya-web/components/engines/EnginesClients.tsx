// Slice 13 Wave D workbenches (consolidated): Planning, Exceptions
// approvals inbox, Reporting, Production. Deterministic engines only —
// rules with thresholds, human approval, honest unfed naming. Responsive
// web UI in the Somnetics-style shell (layout language only).
// Critical/High fixes: suggestion/case/work-order/BOM/work-centre lists
// with lifecycle actions, real typed inputs (nothing fabricated),
// permission-gated write buttons, per-section error states.
'use client';
import { useState, useTransition, type ReactNode } from 'react';
import { useRouter } from 'next/navigation';
import {
  DETECTION_KINDS, FORECAST_METHODS, NAMED_KPIS, SEVERITIES,
  SUBCONTRACT_LEGS, caseActions, severityTone, suggestionActions,
  workOrderActions,
  type Bom, type CalendarPeriod, type CapacityRow, type CaseNote,
  type Coverage, type DetectionRule, type ExceptionCaseRow, type Execution,
  type OtbBudget, type OtbCommitment, type ReplenishmentSuggestion,
  type ReportSchedule, type WorkCentre, type WorkOrder,
} from '@/lib/engines-shared';
import type { SectionState } from '@/lib/section-state';
import SectionError from '@/components/ui/SectionError';
import {
  actualAction, activateBomAction, addBomLineAction, addCaseNoteAction,
  calendarAction, caseVerbAction, costVarianceAction, createBomAction,
  createWorkCentreAction, createWorkOrderAction, decideAction,
  evaluateAction, executeAction, forecastAction, kpiComputeAction,
  loadCaseNotesAction, mrpAction, otbAction, productionActualAction,
  proposeAction, recomputeAction, releaseOtbAction, replenishmentAction,
  routingAction, ruleAction, runDueAction, scheduleAction, slaSweepAction,
  subcontractLegAction, suggestionVerbAction, workOrderVerbAction,
  type EngineActionResult,
} from './actions';

const input = 'min-h-[44px] rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn = 'min-h-[44px] rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';
const section = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const heading = 'mb-3 text-base font-semibold text-ink-strong';
const labelCls = 'flex flex-col gap-1 text-xs text-slate-400';

function Field({ label, children }: { label: string; children: ReactNode }) {
  return <label className={labelCls}>{label}{children}</label>;
}
function PermHint({ show, perm }: { show: boolean; perm: string }) {
  return show ? <span className="text-xs text-slate-400">Needs {perm}</span> : null;
}
const n = (v: string) => (v.trim() === '' ? NaN : Number(v));

function useRun() {
  const router = useRouter();
  const [, start] = useTransition();
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const run = (p: Promise<EngineActionResult>,
    onOk?: (r: EngineActionResult) => void) => start(async () => {
    const r = await p;
    setErr(r.ok ? null : r.error ?? 'Failed');
    setMsg(r.ok ? r.note ?? 'Done' : null);
    if (r.ok) { onOk?.(r); router.refresh(); }
  });
  const banner: ReactNode = (
    <>
      {err && <div role="alert" className="mb-4 rounded-lg border border-red-500 bg-red-500/10 px-4 py-2 text-sm text-red-300">{err}</div>}
      {msg && <div role="status" className="mb-4 break-all rounded-lg border border-teal-500 bg-teal-500/10 px-4 py-2 text-sm text-teal-200">{msg}</div>}
    </>
  );
  return { run, banner, setErr };
}

export type PlanningData = {
  calendar: CalendarPeriod[]; suggestions: ReplenishmentSuggestion[];
  budgets: OtbBudget[]; permissions: string[];
  errors: Record<string, SectionState>;
};

export function PlanningClient({ data }: { data: PlanningData }) {
  const { run, banner } = useRun();
  const canWrite = data.permissions.includes('planning.write');
  const canRun = data.permissions.includes('planning.engine.run');
  const canOtb = data.permissions.includes('planning.otb.commit');
  const [sku, setSku] = useState(''); const [store, setStore] = useState('');
  const [period, setPeriod] = useState(''); const [qty, setQty] = useState('');
  const [source, setSource] = useState('POS'); const [docKey, setDocKey] = useState('');
  const [method, setMethod] = useState<string>('MOVING_AVERAGE');
  const [windowP, setWindowP] = useState(''); const [alpha, setAlpha] = useState('');
  const [seasonal, setSeasonal] = useState(''); const [damping, setDamping] = useState('');
  const [horizon, setHorizon] = useState('');
  const [lead, setLead] = useState(''); const [fcQty, setFcQty] = useState(''); const [safety, setSafety] = useState('');
  const [atp, setAtp] = useState(''); const [transit, setTransit] = useState('');
  const [minQ, setMinQ] = useState(''); const [maxQ, setMaxQ] = useState('');
  const [presQ, setPresQ] = useState(''); const [srcKind, setSrcKind] = useState('PO');
  const [supplier, setSupplier] = useState(''); const [fromStore, setFromStore] = useState('');
  const [calCode, setCalCode] = useState(''); const [gran, setGran] = useState('MONTH');
  const [calStart, setCalStart] = useState(''); const [calEnd, setCalEnd] = useState('');
  const [budget, setBudget] = useState(''); const [po, setPo] = useState('');
  const [amount, setAmount] = useState(''); const [mode, setMode] = useState('BLOCK');
  const [commitments, setCommitments] = useState<OtbCommitment[]>([]);
  const [releaseId, setReleaseId] = useState('');
  const [linkedDoc, setLinkedDoc] = useState<Record<string, string>>({});
  return <div>{banner}
    <section className={section}><h2 className={heading}>Replenishment suggestions — human approval</h2>
      <SectionError state={data.errors.suggestions} what="Replenishment suggestions" />
      {data.suggestions.length === 0
        ? <p className="text-sm text-slate-400">No suggestions yet — compute one below; it stays PENDING until approved.</p>
        : data.suggestions.map((s) => (
          <div key={s.id} className="border-t border-panel-border py-2 text-sm">
            <strong>{s.status}</strong> · qty {s.suggestedQty} · SKU {s.skuId.slice(0, 8)}… · store {s.storeId.slice(0, 8)}…
            {s.reason && <div className="text-xs text-slate-400">{s.reason}</div>}
            <div className="mt-1 flex flex-wrap items-end gap-2">
              {suggestionActions(s.status).includes('approve') &&
                <button className={btn} disabled={!canWrite} onClick={() => run(suggestionVerbAction(s.id, 'approve'))}>Approve</button>}
              {suggestionActions(s.status).includes('reject') &&
                <button className={btn} disabled={!canWrite} onClick={() => run(suggestionVerbAction(s.id, 'reject'))}>Reject</button>}
              {suggestionActions(s.status).includes('mark-ordered') && <>
                <Field label="Linked PO/document id (optional)">
                  <input className={input} value={linkedDoc[s.id] ?? ''}
                    onChange={(e) => setLinkedDoc({ ...linkedDoc, [s.id]: e.target.value })} />
                </Field>
                <button className={btn} disabled={!canWrite}
                  onClick={() => run(suggestionVerbAction(s.id, 'mark-ordered', linkedDoc[s.id] ?? ''))}>
                  Mark ordered</button>
              </>}
              <PermHint show={!canWrite} perm="planning.write" />
            </div>
          </div>))}
    </section>
    <section className={section}><h2 className={heading}>Planning calendar (shared WEEK/MONTH periods)</h2>
      <SectionError state={data.errors.calendar} what="Planning calendar" />
      {data.calendar.length === 0
        ? <p className="text-sm text-slate-400">No calendar periods yet.</p>
        : <ul className="text-sm">{data.calendar.map((c) => (
          <li key={c.id} className="border-t border-panel-border py-1">
            {c.code} · {c.granularity} · {c.startsOn} → {c.endsOn} · {c.isOpen ? 'OPEN' : 'CLOSED'}
          </li>))}</ul>}
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <Field label="Period code"><input className={input} placeholder="2026-12" value={calCode} onChange={(e) => setCalCode(e.target.value)} /></Field>
        <Field label="Granularity"><select className={input} value={gran} onChange={(e) => setGran(e.target.value)}>
          <option>MONTH</option><option>WEEK</option></select></Field>
        <Field label="Starts"><input type="date" className={input} value={calStart} onChange={(e) => setCalStart(e.target.value)} /></Field>
        <Field label="Ends"><input type="date" className={input} value={calEnd} onChange={(e) => setCalEnd(e.target.value)} /></Field>
        <button className={btn} disabled={!canWrite} onClick={() => run(calendarAction(calCode, gran, calStart, calEnd))}>Add period</button>
        <PermHint show={!canWrite} perm="planning.write" />
      </div></section>
    <section className={section}><h2 className={heading}>Demand actuals → deterministic forecast → replenishment</h2>
      <p className="mb-3 text-sm text-slate-400">Actuals net POS/Orders minus Returns. Forecast is an explicit rule with explain — no model, never invented from nothing. ATP/in-transit are entered from Inventory (Planning never reads its database).</p>
      <div className="flex flex-wrap items-end gap-2">
        <Field label="SKU id"><input className={input} value={sku} onChange={(e) => setSku(e.target.value)} /></Field>
        <Field label="Store id"><input className={input} value={store} onChange={(e) => setStore(e.target.value)} /></Field>
        <Field label="Period"><input className={input} placeholder="2026-12" value={period} onChange={(e) => setPeriod(e.target.value)} /></Field>
        <Field label="Actual qty"><input className={input} inputMode="decimal" value={qty} onChange={(e) => setQty(e.target.value)} /></Field>
        <Field label="Source"><select className={input} value={source} onChange={(e) => setSource(e.target.value)}>
          <option>POS</option><option>ORDERS</option><option>RETURNS</option></select></Field>
        <Field label="Source document key"><input className={input} value={docKey} onChange={(e) => setDocKey(e.target.value)} /></Field>
        <button className={btn} disabled={!canWrite}
          onClick={() => run(actualAction(sku, store, period, source, n(qty), docKey))}>Record actual</button>
      </div>
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <Field label="Method"><select className={input} value={method} onChange={(e) => setMethod(e.target.value)}>
          {FORECAST_METHODS.map((m) => <option key={m}>{m}</option>)}</select></Field>
        <Field label="Window periods"><input className={input} inputMode="numeric" value={windowP} onChange={(e) => setWindowP(e.target.value)} /></Field>
        <Field label="Alpha (smoothing)"><input className={input} inputMode="decimal" value={alpha} onChange={(e) => setAlpha(e.target.value)} /></Field>
        <Field label="Seasonal factor"><input className={input} inputMode="decimal" value={seasonal} onChange={(e) => setSeasonal(e.target.value)} /></Field>
        <Field label="Trend damping"><input className={input} inputMode="decimal" value={damping} onChange={(e) => setDamping(e.target.value)} /></Field>
        <Field label="Horizon periods"><input className={input} inputMode="numeric" value={horizon} onChange={(e) => setHorizon(e.target.value)} /></Field>
        <button className={btn} disabled={!canRun}
          onClick={() => run(forecastAction(sku, store, method, n(windowP), n(alpha), n(seasonal), n(damping), n(horizon), period))}>
          Run forecast</button>
        <PermHint show={!canRun} perm="planning.engine.run" />
      </div>
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <Field label="Forecast qty/period"><input className={input} inputMode="decimal" value={fcQty} onChange={(e) => setFcQty(e.target.value)} /></Field>
        <Field label="Periods in lead time"><input className={input} inputMode="numeric" value={lead} onChange={(e) => setLead(e.target.value)} /></Field>
        <Field label="Safety stock"><input className={input} inputMode="decimal" value={safety} onChange={(e) => setSafety(e.target.value)} /></Field>
        <Field label="ATP qty"><input className={input} inputMode="decimal" value={atp} onChange={(e) => setAtp(e.target.value)} /></Field>
        <Field label="In-transit qty"><input className={input} inputMode="decimal" value={transit} onChange={(e) => setTransit(e.target.value)} /></Field>
        <Field label="Min qty"><input className={input} inputMode="decimal" value={minQ} onChange={(e) => setMinQ(e.target.value)} /></Field>
        <Field label="Max qty (0 = none)"><input className={input} inputMode="decimal" value={maxQ} onChange={(e) => setMaxQ(e.target.value)} /></Field>
        <Field label="Presentation qty"><input className={input} inputMode="decimal" value={presQ} onChange={(e) => setPresQ(e.target.value)} /></Field>
        <Field label="Source kind"><select className={input} value={srcKind} onChange={(e) => setSrcKind(e.target.value)}>
          <option>PO</option><option>TRANSFER</option></select></Field>
        <Field label="Supplier id (optional)"><input className={input} value={supplier} onChange={(e) => setSupplier(e.target.value)} /></Field>
        <Field label="From store id (optional)"><input className={input} value={fromStore} onChange={(e) => setFromStore(e.target.value)} /></Field>
        <button className={btn} disabled={!canRun} onClick={() => run(replenishmentAction({
          skuId: sku, storeId: store, forecastQtyPerPeriod: n(fcQty),
          periodsInLeadTime: n(lead), safetyStockQty: n(safety), atpQty: n(atp),
          inTransitQty: n(transit), minQty: n(minQ), maxQty: n(maxQ),
          presentationQty: n(presQ), sourceKind: srcKind,
          supplierId: supplier, fromStoreId: fromStore,
        }))}>Compute replenishment</button>
      </div></section>
    <section className={section}><h2 className={heading}>Open-to-buy budgets &amp; commitments (WARN / BLOCK)</h2>
      <SectionError state={data.errors.budgets} what="OTB budgets" />
      {data.budgets.length === 0
        ? <p className="text-sm text-slate-400">No OTB budgets yet.</p>
        : data.budgets.map((b) => (
          <div key={b.id} className="border-t border-panel-border py-1 text-sm">
            {b.period} · budget ₹{b.budgetAmount} · spent ₹{b.spentAmount} · id {b.id.slice(0, 8)}…
            <button className={`${btn} ml-2`} onClick={() => setBudget(b.id)}>Use for commitment</button>
          </div>))}
      <p className="mt-2 text-xs text-slate-400">
        Backend note: there is no list-commitments endpoint yet (commit + release-by-id only),
        so commitments made in this session are listed below; older ones can be released by id.
      </p>
      {commitments.map((c) => (
        <div key={c.id} className="border-t border-panel-border py-2 text-sm">
          {c.status} · ₹{c.amount} · {c.decision} · commitment {c.id.slice(0, 8)}… · PO {c.purchaseOrderId.slice(0, 8)}…
          {c.status !== 'RELEASED' &&
            <button className={`${btn} ml-2`} disabled={!canOtb}
              onClick={() => run(releaseOtbAction(c.id), () =>
                setCommitments(commitments.map((x) => x.id === c.id ? { ...x, status: 'RELEASED' } : x)))}>
              Release</button>}
        </div>))}
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <Field label="OTB budget id"><input className={input} value={budget} onChange={(e) => setBudget(e.target.value)} /></Field>
        <Field label="Purchase order id"><input className={input} value={po} onChange={(e) => setPo(e.target.value)} /></Field>
        <Field label="Amount"><input className={input} inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} /></Field>
        <Field label="Mode"><select className={input} value={mode} onChange={(e) => setMode(e.target.value)}>
          <option>BLOCK</option><option>WARN</option></select></Field>
        <button className={btn} disabled={!canOtb} onClick={() => run(
          otbAction(budget, po, n(amount), mode),
          (r) => { if (r.id) setCommitments([...commitments, {
            id: r.id, otbBudgetId: budget, purchaseOrderId: po,
            amount: n(amount), decision: mode, status: 'COMMITTED',
          }]); })}>Commit</button>
        <PermHint show={!canOtb} perm="planning.otb.commit" />
      </div>
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <Field label="Release commitment by id"><input className={input} value={releaseId} onChange={(e) => setReleaseId(e.target.value)} /></Field>
        <button className={btn} disabled={!canOtb || !releaseId}
          onClick={() => run(releaseOtbAction(releaseId))}>Release</button>
      </div></section>
  </div>;
}

export type ExceptionsData = {
  rules: DetectionRule[]; pending: Execution[]; cases: ExceptionCaseRow[];
  executions: Execution[];
  audit: { entries: number; intact: boolean } | null; permissions: string[];
  errors: Record<string, SectionState>;
};

export function ExceptionsClient({ data }: { data: ExceptionsData }) {
  const { run, banner, setErr } = useRun();
  const canApprove = data.permissions.includes('exceptions.execute.approve');
  const canWrite = data.permissions.includes('exceptions.write');
  const canRule = data.permissions.includes('exceptions.rule.manage');
  // Rule form: prefilled from the existing rule on Edit — severity/SLA/route
  // are never silently reset to MEDIUM/24/null.
  const [code, setCode] = useState(''); const [kind, setKind] = useState<string>('CASH_VARIANCE');
  const [threshold, setThreshold] = useState(''); const [severity, setSeverity] = useState('MEDIUM');
  const [sla, setSla] = useState(''); const [routeTo, setRouteTo] = useState('');
  const [editingCode, setEditingCode] = useState<string | null>(null);
  const [entity, setEntity] = useState(''); const [entityType, setEntityType] = useState('');
  const [value, setValue] = useState(''); const [detail, setDetail] = useState('');
  const [bizDate, setBizDate] = useState('');
  const [type, setType] = useState('PRICE');
  const [before, setBefore] = useState(''); const [after, setAfter] = useState('');
  const [explain, setExplain] = useState('');
  const [autoClose, setAutoClose] = useState('');
  const [assignee, setAssignee] = useState<Record<string, string>>({});
  const [noteText, setNoteText] = useState<Record<string, string>>({});
  const [notes, setNotes] = useState<Record<string, CaseNote[]>>({});
  const [, startNotes] = useTransition();
  const loadNotes = (caseId: string) => startNotes(async () => {
    const r = await loadCaseNotesAction(caseId);
    if (!r.ok) { setErr(r.error ?? 'Notes failed'); return; }
    setNotes({ ...notes, [caseId]: r.notes });
  });
  const editRule = (r: DetectionRule) => {
    setEditingCode(r.code); setCode(r.code); setKind(r.kind);
    setThreshold(String(r.threshold)); setSeverity(r.baseSeverity);
    setSla(String(r.slaHours)); setRouteTo(r.routeToUserId ?? '');
  };
  return <div>{banner}
    <section className={section}><h2 className={heading}>Approvals inbox — human gate</h2>
      <p className="mb-3 text-sm text-slate-400">Nothing executes without maker-checker approval. Future home-grown C# SLM agents propose here as callers; deterministic rules propose today.</p>
      <SectionError state={data.errors.inbox} what="Approvals inbox" />
      {data.pending.length === 0
        ? <p className="text-sm text-slate-400">No pending approvals.</p>
        : data.pending.map((e) => (
          <div key={e.id} className="border-t border-panel-border py-2 text-sm">
            <strong>{e.recommendationType}</strong> · {e.sourceKind} · {e.explain}
            <div className="text-xs text-slate-400">before {e.beforeJson} → after {e.afterJson}</div>
            <div className="mt-1 flex gap-2">
              <button className={btn} disabled={!canApprove} onClick={() => run(decideAction(e.id, true))}>Approve</button>
              <button className={btn} disabled={!canApprove} onClick={() => run(decideAction(e.id, false))}>Reject</button>
              <PermHint show={!canApprove} perm="exceptions.execute.approve" />
            </div>
          </div>))}
      <SectionError state={data.errors.executions} what="Executions" />
      {data.executions.filter((e) => e.status === 'APPROVED' || e.status === 'EXECUTED').map((e) => (
        <div key={e.id} className="border-t border-panel-border py-2 text-sm">
          {e.recommendationType} · {e.status} · {e.explain}
          <div className="mt-1 flex gap-2">
            {e.status === 'APPROVED' && <button className={btn} disabled={!canApprove} onClick={() => run(executeAction(e.id, false))}>Execute</button>}
            {e.status === 'EXECUTED' && <button className={btn} disabled={!canApprove} onClick={() => run(executeAction(e.id, true))}>Roll back</button>}
          </div>
        </div>))}
      <h3 className="mt-4 text-sm font-semibold text-ink-strong">Propose a change (real before/after — nothing is prefilled)</h3>
      <div className="mt-2 flex flex-wrap items-end gap-2">
        <Field label="Type"><select className={input} value={type} onChange={(e) => setType(e.target.value)}>
          <option>PRICE</option><option>STOCK</option><option>PAYMENT</option><option>FINANCE</option>
        </select></Field>
        <Field label="Entity id"><input className={input} value={entity} onChange={(e) => setEntity(e.target.value)} /></Field>
        <Field label="Before (JSON, current value)">
          <textarea className={input} rows={2} placeholder='{"price": 99}' value={before} onChange={(e) => setBefore(e.target.value)} /></Field>
        <Field label="After (JSON, proposed value)">
          <textarea className={input} rows={2} placeholder='{"price": 90}' value={after} onChange={(e) => setAfter(e.target.value)} /></Field>
        <Field label="Explain (why)">
          <input className={input} value={explain} onChange={(e) => setExplain(e.target.value)} /></Field>
        <button className={btn} disabled={!canWrite}
          onClick={() => run(proposeAction(type, entity, before, after, explain))}>Propose change</button>
        <PermHint show={!canWrite} perm="exceptions.write" />
      </div></section>
    <section className={section}><h2 className={heading}>Cases (severity / SLA) — assign, investigate, resolve, close, notes</h2>
      <SectionError state={data.errors.cases} what="Exception cases" />
      {data.cases.length === 0
        ? <p className="text-sm text-slate-400">No cases.</p>
        : data.cases.map((c) => (
          <div key={c.id} className="border-t border-panel-border py-2 text-sm">
            <span className={severityTone(c.severity)}>{c.severity ?? '—'}</span>{' '}
            <strong>{c.status}</strong> · {c.caseNumber} · {c.title}
            <div className="text-xs text-slate-400">
              rule {c.ruleCode ?? '—'} · assigned {c.assignedTo ?? 'nobody'} ·
              SLA {c.slaDueAt ?? '—'} · escalation {c.escalationLevel}
            </div>
            <div className="mt-1 flex flex-wrap items-end gap-2">
              {caseActions(c.status).includes('assign') && <>
                <Field label="Assignee user id">
                  <input className={input} value={assignee[c.id] ?? ''}
                    onChange={(e) => setAssignee({ ...assignee, [c.id]: e.target.value })} /></Field>
                <button className={btn} disabled={!canWrite}
                  onClick={() => run(caseVerbAction(c.id, 'assign', assignee[c.id] ?? ''))}>Assign</button>
              </>}
              {caseActions(c.status).includes('start-investigation') &&
                <button className={btn} disabled={!canWrite}
                  onClick={() => run(caseVerbAction(c.id, 'start-investigation'))}>Start investigation</button>}
              {caseActions(c.status).includes('resolve') &&
                <button className={btn} disabled={!canWrite}
                  onClick={() => run(caseVerbAction(c.id, 'resolve'))}>Resolve</button>}
              {caseActions(c.status).includes('close') &&
                <button className={btn} disabled={!canWrite}
                  onClick={() => run(caseVerbAction(c.id, 'close'))}>Close</button>}
              <button className={btn} onClick={() => loadNotes(c.id)}>Notes</button>
              <PermHint show={!canWrite} perm="exceptions.write" />
            </div>
            {notes[c.id] && (
              <ul className="mt-2 space-y-1 text-xs text-slate-300">
                {notes[c.id].length === 0 && <li className="text-slate-400">No notes yet.</li>}
                {notes[c.id].map((nt) => (
                  <li key={nt.id}>{nt.createdAt} · {nt.author.slice(0, 8)}… — {nt.note}</li>))}
              </ul>)}
            <div className="mt-2 flex flex-wrap items-end gap-2">
              <Field label="Add note (append-only)">
                <input className={input} value={noteText[c.id] ?? ''}
                  onChange={(e) => setNoteText({ ...noteText, [c.id]: e.target.value })} /></Field>
              <button className={btn} disabled={!canWrite || !(noteText[c.id] ?? '').trim()}
                onClick={() => run(addCaseNoteAction(c.id, noteText[c.id] ?? ''),
                  () => { setNoteText({ ...noteText, [c.id]: '' }); loadNotes(c.id); })}>
                Add note</button>
            </div>
          </div>))}
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <Field label="SLA sweep: auto-close resolved after days">
          <input className={input} inputMode="numeric" value={autoClose} onChange={(e) => setAutoClose(e.target.value)} /></Field>
        <button className={btn} disabled={!canWrite} onClick={() => run(slaSweepAction(n(autoClose)))}>Run SLA sweep</button>
      </div>
      <SectionError state={data.errors.audit} what="Audit chain" />
      {data.audit && <p className="mt-2 text-sm text-slate-400">
        Audit chain: {data.audit.entries} entries, {data.audit.intact ? 'intact ✓' : 'BROKEN ✗'}</p>}
    </section>
    <section className={section}><h2 className={heading}>Deterministic detection rules</h2>
      <SectionError state={data.errors.rules} what="Detection rules" />
      {data.rules.length === 0 && <p className="text-sm text-slate-400">No rules yet.</p>}
      {data.rules.map((r) => (
        <div key={r.id} className="flex flex-wrap items-center gap-2 border-t border-panel-border py-1 text-sm">
          <span>{r.code} · {r.kind} &gt; {r.threshold} · {r.baseSeverity} · SLA {r.slaHours}h
            {r.routeToUserId ? ` · route ${r.routeToUserId.slice(0, 8)}…` : ''} · {r.isActive ? 'active' : 'inactive'}</span>
          <button className={btn} disabled={!canRule} onClick={() => editRule(r)}>Edit</button>
        </div>))}
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <Field label="Rule code"><input className={input} value={code} onChange={(e) => setCode(e.target.value)} /></Field>
        <Field label={editingCode ? 'Kind (fixed for existing rule)' : 'Kind'}>
          <select className={input} value={kind} disabled={editingCode !== null}
            onChange={(e) => setKind(e.target.value)}>
            {DETECTION_KINDS.map((k) => <option key={k}>{k}</option>)}
          </select></Field>
        <Field label="Threshold"><input className={input} inputMode="decimal" value={threshold} onChange={(e) => setThreshold(e.target.value)} /></Field>
        <Field label="Base severity"><select className={input} value={severity} onChange={(e) => setSeverity(e.target.value)}>
          {SEVERITIES.map((s) => <option key={s}>{s}</option>)}</select></Field>
        <Field label="SLA hours"><input className={input} inputMode="numeric" value={sla} onChange={(e) => setSla(e.target.value)} /></Field>
        <Field label="Route to user id (optional)"><input className={input} value={routeTo} onChange={(e) => setRouteTo(e.target.value)} /></Field>
        <button className={btn} disabled={!canRule}
          onClick={() => run(ruleAction(code, kind, n(threshold), severity, n(sla), routeTo),
            () => setEditingCode(null))}>
          {editingCode ? `Save ${editingCode}` : 'Save rule'}</button>
        {editingCode && <button className={btn} onClick={() => {
          setEditingCode(null); setCode(''); setThreshold(''); setSla(''); setRouteTo('');
        }}>New rule</button>}
        <PermHint show={!canRule} perm="exceptions.rule.manage" />
      </div>
      <h3 className="mt-4 text-sm font-semibold text-ink-strong">Evaluate an observation</h3>
      <div className="mt-2 flex flex-wrap items-end gap-2">
        <Field label="Kind"><select className={input} value={kind} onChange={(e) => setKind(e.target.value)}>
          {DETECTION_KINDS.map((k) => <option key={k}>{k}</option>)}</select></Field>
        <Field label="Entity type"><input className={input} placeholder="Store / Till / SKU" value={entityType} onChange={(e) => setEntityType(e.target.value)} /></Field>
        <Field label="Entity id"><input className={input} value={entity} onChange={(e) => setEntity(e.target.value)} /></Field>
        <Field label="Observed value"><input className={input} inputMode="decimal" value={value} onChange={(e) => setValue(e.target.value)} /></Field>
        <Field label="Detail"><input className={input} value={detail} onChange={(e) => setDetail(e.target.value)} /></Field>
        <Field label="Business date"><input type="date" className={input} value={bizDate} onChange={(e) => setBizDate(e.target.value)} /></Field>
        <button className={btn} disabled={!canWrite}
          onClick={() => run(evaluateAction(kind, entityType, entity, n(value), detail, bizDate))}>
          Evaluate observation</button>
      </div></section>
  </div>;
}

export type ReportingData = {
  coverage: Coverage | null; schedules: ReportSchedule[];
  staleCount: number | null; permissions: string[];
  errors: Record<string, SectionState>;
};

export function ReportingClient({ data }: { data: ReportingData }) {
  const { run, banner } = useRun();
  const canRead = data.permissions.includes('reporting.read');
  const canManage = data.permissions.includes('reporting.snapshot.manage');
  const [kpi, setKpi] = useState<string>('K12');
  const [components, setComponents] = useState('');
  const [period, setPeriod] = useState('');
  const [reportCode, setReportCode] = useState(''); const [cadence, setCadence] = useState('DAILY');
  const [role, setRole] = useState(''); const [channel, setChannel] = useState('EMAIL');
  const [nextDue, setNextDue] = useState('');
  const cov = data.coverage;
  return <div>{banner}
    <section className={section}><h2 className={heading}>D8 KPI coverage — unfed named honestly</h2>
      <SectionError state={data.errors.coverage} what="KPI coverage" />
      <SectionError state={data.errors.freshness} what="Snapshot freshness" />
      {cov ? <>
        <p className="mb-2 text-sm">{cov.fed} fed · {cov.recorded} recorded · {cov.unfed.length} unfed of {cov.total} KPIs.
          {data.staleCount !== null && <> Stale snapshots: {data.staleCount}.</>}</p>
        {cov.unfed.length > 0 && <p className="mb-2 text-sm text-amber-300">
          Unfed: {cov.unfed.map((u) => `${u.kpi} (${u.reason})`).join('; ')}</p>}
        <div className="max-h-64 overflow-y-auto text-sm">
          {cov.notes.map((nt) => (
            <div key={nt.kpi} className="border-t border-panel-border py-1">
              <strong>{nt.kpi}</strong> {nt.note}
            </div>))}
        </div></> : <p className="text-sm text-slate-400">Coverage not loaded — see the error above; no figures are shown instead.</p>}
    </section>
    <section className={section}><h2 className={heading}>Named KPI compute (missing inputs named)</h2>
      <div className="flex flex-wrap items-end gap-2">
        <Field label="KPI"><select className={input} value={kpi} onChange={(e) => setKpi(e.target.value)}>
          {NAMED_KPIS.map((k) => <option key={k}>{k}</option>)}</select></Field>
        <Field label="Components (name=value per line, real values)">
          <textarea className={input} rows={3} placeholder={'cogs=\navgInventoryValue='}
            value={components} onChange={(e) => setComponents(e.target.value)} /></Field>
        <button className={btn} disabled={!canRead} onClick={() => run(kpiComputeAction(kpi, components))}>Compute</button>
        <PermHint show={!canRead} perm="reporting.read" />
        <Field label="Recompute period"><input className={input} placeholder="2026-12" value={period} onChange={(e) => setPeriod(e.target.value)} /></Field>
        <button className={btn} disabled={!canManage} onClick={() => run(recomputeAction(period))}>Recompute period</button>
        <PermHint show={!canManage} perm="reporting.snapshot.manage" />
      </div></section>
    <section className={section}><h2 className={heading}>Report schedules (delivery intent; Integration sends)</h2>
      <SectionError state={data.errors.schedules} what="Report schedules" />
      {data.schedules.length === 0 && <p className="text-sm text-slate-400">No schedules yet.</p>}
      {data.schedules.map((s) => (
        <div key={s.id} className="border-t border-panel-border py-1 text-sm">
          {s.reportCode} · {s.cadence} · {s.recipientRole} · {s.channel} · next {s.nextDueAt} · {s.lastIntentStatus} · {s.isActive ? 'active' : 'inactive'}
        </div>))}
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <Field label="Report code"><input className={input} placeholder="R01" value={reportCode} onChange={(e) => setReportCode(e.target.value)} /></Field>
        <Field label="Cadence"><select className={input} value={cadence} onChange={(e) => setCadence(e.target.value)}>
          <option>DAILY</option><option>WEEKLY</option><option>MONTHLY</option></select></Field>
        <Field label="Recipient role"><input className={input} placeholder="STORE_MANAGER" value={role} onChange={(e) => setRole(e.target.value)} /></Field>
        <Field label="Channel"><select className={input} value={channel} onChange={(e) => setChannel(e.target.value)}>
          <option>EMAIL</option><option>WHATSAPP</option><option>WEBHOOK</option></select></Field>
        <Field label="Next due"><input type="datetime-local" className={input} value={nextDue} onChange={(e) => setNextDue(e.target.value)} /></Field>
        <button className={btn} disabled={!canManage}
          onClick={() => run(scheduleAction(reportCode, cadence, role, channel, nextDue))}>
          Create schedule</button>
        <button className={btn} disabled={!canManage} onClick={() => run(runDueAction())}>Run due schedules</button>
        <PermHint show={!canManage} perm="reporting.snapshot.manage" />
      </div></section>
  </div>;
}

export type ProductionData = {
  capacity: CapacityRow[]; plannedQty: string; workingDays: string;
  workOrders: WorkOrder[]; boms: Bom[]; workCentres: WorkCentre[];
  permissions: string[]; errors: Record<string, SectionState>;
};

const WO_LABEL: Record<string, string> = {
  release: 'Release', start: 'Start', 'submit-for-qc': 'Submit for QC',
  complete: 'Complete', close: 'Close', cancel: 'Cancel',
};

export function ProductionClient({ data }: { data: ProductionData }) {
  const { run, banner } = useRun();
  const canWrite = data.permissions.includes('production.write');
  const canRead = data.permissions.includes('production.read');
  const canCost = data.permissions.includes('production.costing.close');
  const [fg, setFg] = useState(''); const [demand, setDemand] = useState('');
  const [available, setAvailable] = useState('');
  const [woNumber, setWoNumber] = useState(''); const [bomId, setBomId] = useState('');
  const [woStore, setWoStore] = useState(''); const [qtyPlanned, setQtyPlanned] = useState('');
  const [plannedStart, setPlannedStart] = useState(''); const [plannedEnd, setPlannedEnd] = useState('');
  const [idem, setIdem] = useState('');
  const [bomVersion, setBomVersion] = useState(''); const [bomFrom, setBomFrom] = useState('');
  const [bomLines, setBomLines] = useState('');
  const [lineFor, setLineFor] = useState<Record<string, string>>({});
  const [wcCode, setWcCode] = useState(''); const [wcName, setWcName] = useState('');
  const [wcCap, setWcCap] = useState('');
  const [wo, setWo] = useState(''); const [wc, setWc] = useState('');
  const [seq, setSeq] = useState(''); const [opName, setOpName] = useState('');
  const [opMinutes, setOpMinutes] = useState('');
  const [order, setOrder] = useState(''); const [store, setStore] = useState('');
  const [legKind, setLegKind] = useState<string>('MATERIAL_ISSUE');
  const [legQty, setLegQty] = useState(''); const [challan, setChallan] = useState('');
  const [charge, setCharge] = useState(''); const [gst, setGst] = useState('');
  const [cost, setCost] = useState({ stdMaterial: '', stdLabour: '', stdOverhead: '',
    actMaterial: '', actLabour: '', actOverhead: '', qtyProduced: '' });
  const [actPeriod, setActPeriod] = useState(''); const [actProduced, setActProduced] = useState('');
  const [actScrapped, setActScrapped] = useState(''); const [actKey, setActKey] = useState('');
  const costField = (key: keyof typeof cost, label: string) => (
    <Field label={label}><input className={input} inputMode="decimal" value={cost[key]}
      onChange={(e) => setCost({ ...cost, [key]: e.target.value })} /></Field>
  );
  return <div>{banner}
    <section className={section}><h2 className={heading}>Work orders</h2>
      <SectionError state={data.errors.workOrders} what="Work orders" />
      {data.workOrders.length === 0
        ? <p className="text-sm text-slate-400">No work orders yet.</p>
        : data.workOrders.map((w) => (
          <div key={w.id} className="border-t border-panel-border py-2 text-sm">
            <strong>{w.woNumber}</strong> · {w.status} · planned {w.qtyPlanned} · produced {w.qtyProduced}
            <span className="text-xs text-slate-400"> · FG {w.fgSkuId.slice(0, 8)}… · BOM {w.bomId.slice(0, 8)}… · starts {w.plannedStart}</span>
            <div className="mt-1 flex flex-wrap gap-2">
              {workOrderActions(w.status).map((verb) => (
                <button key={verb} className={btn} disabled={!canWrite}
                  onClick={() => run(workOrderVerbAction(w.id, verb))}>{WO_LABEL[verb]}</button>))}
              <button className={btn} onClick={() => { setWo(w.id); setFg(w.fgSkuId); }}>Use below</button>
              <PermHint show={!canWrite} perm="production.write" />
            </div>
          </div>))}
      <h3 className="mt-4 text-sm font-semibold text-ink-strong">Create work order (DRAFT)</h3>
      <div className="mt-2 flex flex-wrap items-end gap-2">
        <Field label="WO number"><input className={input} value={woNumber} onChange={(e) => setWoNumber(e.target.value)} /></Field>
        <Field label="BOM"><select className={input} value={bomId} onChange={(e) => setBomId(e.target.value)}>
          <option value="">Choose BOM…</option>
          {data.boms.map((b) => <option key={b.id} value={b.id}>
            v{b.version} {b.status} FG {b.fgSkuId.slice(0, 8)}…</option>)}
        </select></Field>
        <Field label="FG SKU id"><input className={input} value={fg} onChange={(e) => setFg(e.target.value)} /></Field>
        <Field label="Store/plant id"><input className={input} value={woStore} onChange={(e) => setWoStore(e.target.value)} /></Field>
        <Field label="Qty planned"><input className={input} inputMode="decimal" value={qtyPlanned} onChange={(e) => setQtyPlanned(e.target.value)} /></Field>
        <Field label="Planned start"><input type="datetime-local" className={input} value={plannedStart} onChange={(e) => setPlannedStart(e.target.value)} /></Field>
        <Field label="Planned end (optional)"><input type="datetime-local" className={input} value={plannedEnd} onChange={(e) => setPlannedEnd(e.target.value)} /></Field>
        <Field label="Idempotency key (optional)"><input className={input} value={idem} onChange={(e) => setIdem(e.target.value)} /></Field>
        <button className={btn} disabled={!canWrite} onClick={() => run(createWorkOrderAction({
          woNumber, bomId, fgSkuId: fg, storeId: woStore, qtyPlanned: n(qtyPlanned),
          plannedStart, plannedEnd, idempotencyKey: idem,
        }))}>Create work order</button>
      </div></section>
    <section className={section}><h2 className={heading}>Bills of material</h2>
      <SectionError state={data.errors.boms} what="BOMs" />
      {data.boms.length === 0
        ? <p className="text-sm text-slate-400">No BOMs yet.</p>
        : data.boms.map((b) => (
          <div key={b.id} className="border-t border-panel-border py-2 text-sm">
            <strong>v{b.version}</strong> · {b.status} · FG {b.fgSkuId.slice(0, 8)}…
            {b.effectiveFrom ? ` · from ${b.effectiveFrom}` : ''}
            <div className="mt-1 flex flex-wrap items-end gap-2">
              {b.status === 'DRAFT' &&
                <button className={btn} disabled={!canWrite}
                  onClick={() => run(activateBomAction(b.id))}>Activate</button>}
              <Field label="Add line: rawSkuId, qtyPerUnit[, scrapPct]">
                <input className={input} value={lineFor[b.id] ?? ''}
                  onChange={(e) => setLineFor({ ...lineFor, [b.id]: e.target.value })} /></Field>
              <button className={btn} disabled={!canWrite}
                onClick={() => run(addBomLineAction(b.id, lineFor[b.id] ?? ''))}>Add line</button>
              <PermHint show={!canWrite} perm="production.write" />
            </div>
          </div>))}
      <h3 className="mt-4 text-sm font-semibold text-ink-strong">Create BOM (DRAFT, new bill version = new row)</h3>
      <div className="mt-2 flex flex-wrap items-end gap-2">
        <Field label="FG SKU id"><input className={input} value={fg} onChange={(e) => setFg(e.target.value)} /></Field>
        <Field label="Bill version"><input className={input} inputMode="numeric" value={bomVersion} onChange={(e) => setBomVersion(e.target.value)} /></Field>
        <Field label="Effective from (optional)"><input type="date" className={input} value={bomFrom} onChange={(e) => setBomFrom(e.target.value)} /></Field>
        <Field label="Lines: rawSkuId, qtyPerUnit[, scrapPct] per line">
          <textarea className={input} rows={3} value={bomLines} onChange={(e) => setBomLines(e.target.value)} /></Field>
        <button className={btn} disabled={!canWrite}
          onClick={() => run(createBomAction(fg, n(bomVersion), bomFrom, bomLines))}>Create BOM</button>
      </div></section>
    <section className={section}><h2 className={heading}>Work centres &amp; capacity board</h2>
      <SectionError state={data.errors.workCentres} what="Work centres" />
      {data.workCentres.length === 0
        ? <p className="text-sm text-slate-400">No work centres yet.</p>
        : data.workCentres.map((c) => (
          <div key={c.id} className="border-t border-panel-border py-1 text-sm">
            {c.code} · {c.name} · capacity/day {c.capacityPerDay ?? '—'}
            <button className={`${btn} ml-2`} onClick={() => setWc(c.id)}>Use below</button>
          </div>))}
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <Field label="Code"><input className={input} value={wcCode} onChange={(e) => setWcCode(e.target.value)} /></Field>
        <Field label="Name"><input className={input} value={wcName} onChange={(e) => setWcName(e.target.value)} /></Field>
        <Field label="Capacity/day (optional)"><input className={input} inputMode="decimal" value={wcCap} onChange={(e) => setWcCap(e.target.value)} /></Field>
        <button className={btn} disabled={!canWrite}
          onClick={() => run(createWorkCentreAction(wcCode, wcName, wcCap))}>Create work centre</button>
        <PermHint show={!canWrite} perm="production.write" />
      </div>
      <form method="get" className="mt-4 flex flex-wrap items-end gap-2">
        <Field label="Capacity: planned qty"><input name="plannedQty" className={input} inputMode="decimal" defaultValue={data.plannedQty} /></Field>
        <Field label="Working days"><input name="workingDays" className={input} inputMode="numeric" defaultValue={data.workingDays} /></Field>
        <button className={btn} type="submit">Recalculate load</button>
      </form>
      <SectionError state={data.errors.capacity} what="Capacity board" />
      {data.capacity.length === 0
        ? <p className="mt-2 text-sm text-slate-400">No capacity rows (no work centres, or enter planned qty above).</p>
        : data.capacity.map((c) => (
          <div key={c.workCentreId} className="border-t border-panel-border py-1 text-sm">
            {c.code} {c.name} · load {c.loadPct}% ({c.requiredMinutes}/{c.availableMinutes} min)
            {c.overloaded && <span className="text-red-300"> OVERLOADED</span>}
          </div>))}
    </section>
    <section className={section}><h2 className={heading}>MRP explosion (BOM + demand, scrap, netting)</h2>
      <div className="flex flex-wrap items-end gap-2">
        <Field label="FG SKU id"><input className={input} value={fg} onChange={(e) => setFg(e.target.value)} /></Field>
        <Field label="Demand qty"><input className={input} inputMode="decimal" value={demand} onChange={(e) => setDemand(e.target.value)} /></Field>
        <Field label="Available by SKU (skuId=qty per line, optional)">
          <textarea className={input} rows={2} value={available} onChange={(e) => setAvailable(e.target.value)} /></Field>
        <button className={btn} disabled={!canRead} onClick={() => run(mrpAction(fg, n(demand), available))}>Explode MRP</button>
        <PermHint show={!canRead} perm="production.read" />
      </div></section>
    <section className={section}><h2 className={heading}>Routing / WIP, subcontracting, costing, actuals</h2>
      <p className="mb-3 text-sm text-slate-400">Subcontracting uses the standard job-work shape — 17.8 still unconfirmed, flagged reversible. Cost variance uses only the standard/actual values you enter.</p>
      <div className="flex flex-wrap items-end gap-2">
        <Field label="Work order id"><input className={input} value={wo} onChange={(e) => setWo(e.target.value)} /></Field>
        <Field label="Work centre id"><input className={input} value={wc} onChange={(e) => setWc(e.target.value)} /></Field>
        <Field label="Sequence"><input className={input} inputMode="numeric" value={seq} onChange={(e) => setSeq(e.target.value)} /></Field>
        <Field label="Operation name"><input className={input} value={opName} onChange={(e) => setOpName(e.target.value)} /></Field>
        <Field label="Std minutes/unit"><input className={input} inputMode="decimal" value={opMinutes} onChange={(e) => setOpMinutes(e.target.value)} /></Field>
        <button className={btn} disabled={!canWrite}
          onClick={() => run(routingAction(wo, wc, n(seq), opName, n(opMinutes)))}>Add routing op</button>
      </div>
      <div className="mt-3 flex flex-wrap items-end gap-2">
        {costField('stdMaterial', 'Std material')}{costField('stdLabour', 'Std labour')}
        {costField('stdOverhead', 'Std overhead')}{costField('actMaterial', 'Actual material')}
        {costField('actLabour', 'Actual labour')}{costField('actOverhead', 'Actual overhead')}
        {costField('qtyProduced', 'Qty produced')}
        <button className={btn} disabled={!canCost} onClick={() => run(costVarianceAction(wo, {
          stdMaterial: n(cost.stdMaterial), stdLabour: n(cost.stdLabour),
          stdOverhead: n(cost.stdOverhead), actMaterial: n(cost.actMaterial),
          actLabour: n(cost.actLabour), actOverhead: n(cost.actOverhead),
          qtyProduced: n(cost.qtyProduced),
        }))}>Compute cost variance</button>
        <PermHint show={!canCost} perm="production.costing.close" />
      </div>
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <Field label="Actual period"><input className={input} placeholder="2026-12" value={actPeriod} onChange={(e) => setActPeriod(e.target.value)} /></Field>
        <Field label="Qty produced (actual)"><input className={input} inputMode="decimal" value={actProduced} onChange={(e) => setActProduced(e.target.value)} /></Field>
        <Field label="Qty scrapped"><input className={input} inputMode="decimal" value={actScrapped} onChange={(e) => setActScrapped(e.target.value)} /></Field>
        <Field label="Source document key"><input className={input} value={actKey} onChange={(e) => setActKey(e.target.value)} /></Field>
        <button className={btn} disabled={!canWrite}
          onClick={() => run(productionActualAction(wo, fg, actPeriod, n(actProduced), n(actScrapped), actKey))}>
          Record actual</button>
      </div>
      <div className="mt-3 flex flex-wrap items-end gap-2">
        <Field label="Subcontract order id"><input className={input} value={order} onChange={(e) => setOrder(e.target.value)} /></Field>
        <Field label="Leg kind"><select className={input} value={legKind} onChange={(e) => setLegKind(e.target.value)}>
          {SUBCONTRACT_LEGS.map((l) => <option key={l}>{l}</option>)}</select></Field>
        <Field label="SKU id"><input className={input} value={fg} onChange={(e) => setFg(e.target.value)} /></Field>
        <Field label="Store id"><input className={input} value={store} onChange={(e) => setStore(e.target.value)} /></Field>
        <Field label="Qty"><input className={input} inputMode="decimal" value={legQty} onChange={(e) => setLegQty(e.target.value)} /></Field>
        <Field label="Challan number (optional)"><input className={input} value={challan} onChange={(e) => setChallan(e.target.value)} /></Field>
        <Field label="Job-work charge (optional)"><input className={input} inputMode="decimal" value={charge} onChange={(e) => setCharge(e.target.value)} /></Field>
        <Field label="GST rate % (optional)"><input className={input} inputMode="decimal" value={gst} onChange={(e) => setGst(e.target.value)} /></Field>
        <button className={btn} disabled={!canWrite}
          onClick={() => run(subcontractLegAction(order, legKind, fg, store, n(legQty), challan, charge, gst))}>
          Record subcontract leg</button>
        <PermHint show={!canWrite} perm="production.write" />
      </div></section>
  </div>;
}
