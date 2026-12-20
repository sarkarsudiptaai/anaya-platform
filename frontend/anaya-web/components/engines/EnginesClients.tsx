// Slice 13 Wave D workbenches (consolidated): Planning, Exceptions
// approvals inbox, Reporting, Production. Deterministic engines only —
// rules with thresholds, human approval, honest unfed naming. Responsive
// web UI in the Somnetics-style shell (layout language only).
'use client';
import { useState, useTransition, type ReactNode } from 'react';
import { useRouter } from 'next/navigation';
import {
  DETECTION_KINDS, FORECAST_METHODS, NAMED_KPIS, severityTone,
  type CalendarPeriod, type CapacityRow, type Coverage, type DetectionRule,
  type Execution, type OpenCase, type ReportSchedule,
} from '@/lib/engines-shared';
import {
  actualAction, calendarAction, costVarianceAction, decideAction,
  evaluateAction, executeAction, forecastAction, kpiComputeAction,
  mrpAction, otbAction, productionActualAction, proposeAction,
  recomputeAction, replenishmentAction, routingAction, ruleAction,
  runDueAction, scheduleAction, slaSweepAction, subcontractLegAction,
  type EngineActionResult,
} from './actions';

const input = 'rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn = 'rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';
const section = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const heading = 'mb-3 text-base font-semibold text-ink-strong';

function useRun() {
  const router = useRouter();
  const [, start] = useTransition();
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const run = (p: Promise<EngineActionResult>) => start(async () => {
    const r = await p;
    setErr(r.ok ? null : r.error ?? 'Failed');
    setMsg(r.ok ? r.note ?? 'Done' : null);
    if (r.ok) router.refresh();
  });
  const banner: ReactNode = (
    <>
      {err && <div role="alert" className="mb-4 rounded-lg border border-red-500 bg-red-500/10 px-4 py-2 text-sm text-red-300">{err}</div>}
      {msg && <div role="status" className="mb-4 break-all rounded-lg border border-teal-500 bg-teal-500/10 px-4 py-2 text-sm text-teal-200">{msg}</div>}
    </>
  );
  return { run, banner };
}

export function PlanningClient({ data }: {
  data: { calendar: CalendarPeriod[]; permissions: string[] };
}) {
  const { run, banner } = useRun();
  const canRun = data.permissions.includes('planning.engine.run');
  const [sku, setSku] = useState(''); const [store, setStore] = useState('');
  const [period, setPeriod] = useState('2026-12'); const [qty, setQty] = useState('100');
  const [method, setMethod] = useState<string>('MOVING_AVERAGE');
  const [budget, setBudget] = useState(''); const [po, setPo] = useState('');
  const [amount, setAmount] = useState('1000'); const [mode, setMode] = useState('BLOCK');
  return <div>{banner}
    <section className={section}><h2 className={heading}>Planning calendar (shared WEEK/MONTH periods)</h2>
      {data.calendar.length === 0
        ? <p className="text-sm text-slate-400">No calendar periods yet.</p>
        : <ul className="text-sm">{data.calendar.map((c) => (
          <li key={c.id} className="border-t border-panel-border py-1">
            {c.code} · {c.granularity} · {c.startsOn} → {c.endsOn} · {c.isOpen ? 'OPEN' : 'CLOSED'}
          </li>))}</ul>}
      <div className="mt-3 flex flex-wrap gap-2">
        <input className={input} value={period} onChange={(e) => setPeriod(e.target.value)} aria-label="Period code" />
        <button className={btn} onClick={() => run(calendarAction(period, `${period}-01`, `${period}-28`))}>Add month</button>
      </div></section>
    <section className={section}><h2 className={heading}>Demand actuals → deterministic forecast</h2>
      <p className="mb-3 text-sm text-slate-400">Actuals net POS/Orders minus Returns. Forecast is an explicit rule (moving average / weighted / smoothing / seasonal / trend) with explain — no model, never invented from nothing.</p>
      <div className="flex flex-wrap gap-2">
        <input className={input} placeholder="SKU id" value={sku} onChange={(e) => setSku(e.target.value)} />
        <input className={input} placeholder="Store id" value={store} onChange={(e) => setStore(e.target.value)} />
        <input className={input} placeholder="Qty" value={qty} onChange={(e) => setQty(e.target.value)} />
        <select className={input} value={method} onChange={(e) => setMethod(e.target.value)}>
          {FORECAST_METHODS.map((m) => <option key={m}>{m}</option>)}
        </select>
        <button className={btn} onClick={() => run(actualAction(sku, store, period, 'POS', Number(qty), `UI-${period}-${sku}`))}>Record actual</button>
        <button className={btn} disabled={!canRun} onClick={() => run(forecastAction(sku, store, method, 3, 1, 3, period))}>Run forecast</button>
        <button className={btn} disabled={!canRun} onClick={() => run(replenishmentAction(sku, store, Number(qty), 0, 0))}>Compute replenishment</button>
      </div></section>
    <section className={section}><h2 className={heading}>Open-to-buy commitment (WARN / BLOCK)</h2>
      <div className="flex flex-wrap gap-2">
        <input className={input} placeholder="OTB budget id" value={budget} onChange={(e) => setBudget(e.target.value)} />
        <input className={input} placeholder="Purchase order id" value={po} onChange={(e) => setPo(e.target.value)} />
        <input className={input} placeholder="Amount" value={amount} onChange={(e) => setAmount(e.target.value)} />
        <select className={input} value={mode} onChange={(e) => setMode(e.target.value)}>
          <option>BLOCK</option><option>WARN</option>
        </select>
        <button className={btn} onClick={() => run(otbAction(budget, po, Number(amount), mode))}>Commit</button>
      </div></section>
  </div>;
}

export function ExceptionsClient({ data }: {
  data: {
    rules: DetectionRule[]; pending: Execution[]; openCases: OpenCase[];
    executions: Execution[];
    audit: { entries: number; intact: boolean } | null; permissions: string[];
  };
}) {
  const { run, banner } = useRun();
  const canApprove = data.permissions.includes('exceptions.execute.approve');
  const [code, setCode] = useState('CASH-VAR'); const [kind, setKind] = useState<string>('CASH_VARIANCE');
  const [threshold, setThreshold] = useState('100');
  const [entity, setEntity] = useState(''); const [value, setValue] = useState('500');
  const [type, setType] = useState('PRICE');
  return <div>{banner}
    <section className={section}><h2 className={heading}>Approvals inbox — human gate</h2>
      <p className="mb-3 text-sm text-slate-400">Nothing executes without maker-checker approval. Future home-grown C# SLM agents propose here as callers; deterministic rules propose today.</p>
      {data.pending.length === 0
        ? <p className="text-sm text-slate-400">No pending approvals.</p>
        : data.pending.map((e) => (
          <div key={e.id} className="border-t border-panel-border py-2 text-sm">
            <strong>{e.recommendationType}</strong> · {e.sourceKind} · {e.explain}
            <div className="text-xs text-slate-400">before {e.beforeJson} → after {e.afterJson}</div>
            <div className="mt-1 flex gap-2">
              <button className={btn} disabled={!canApprove} onClick={() => run(decideAction(e.id, true))}>Approve</button>
              <button className={btn} disabled={!canApprove} onClick={() => run(decideAction(e.id, false))}>Reject</button>
            </div>
          </div>))}
      {data.executions.filter((e) => e.status === 'APPROVED' || e.status === 'EXECUTED').map((e) => (
        <div key={e.id} className="border-t border-panel-border py-2 text-sm">
          {e.recommendationType} · {e.status}
          <div className="mt-1 flex gap-2">
            {e.status === 'APPROVED' && <button className={btn} disabled={!canApprove} onClick={() => run(executeAction(e.id, false))}>Execute</button>}
            {e.status === 'EXECUTED' && <button className={btn} disabled={!canApprove} onClick={() => run(executeAction(e.id, true))}>Roll back</button>}
          </div>
        </div>))}
      <div className="mt-3 flex flex-wrap gap-2">
        <select className={input} value={type} onChange={(e) => setType(e.target.value)}>
          <option>PRICE</option><option>STOCK</option><option>PAYMENT</option><option>FINANCE</option>
        </select>
        <input className={input} placeholder="Entity id" value={entity} onChange={(e) => setEntity(e.target.value)} />
        <button className={btn} onClick={() => run(proposeAction(type, entity, '{"value":100}', '{"value":90}', 'UI proposal'))}>Propose change</button>
      </div></section>
    <section className={section}><h2 className={heading}>Open cases (severity / SLA)</h2>
      {data.openCases.length === 0
        ? <p className="text-sm text-slate-400">No open cases.</p>
        : data.openCases.map((c) => (
          <div key={c.id} className="border-t border-panel-border py-1 text-sm">
            <span className={severityTone(c.severity)}>{c.severity ?? '—'}</span>{' '}
            {c.caseNumber} · {c.title} · SLA {c.slaDueAt ?? '—'} · escalation {c.escalationLevel}
          </div>))}
      <button className={`${btn} mt-3`} onClick={() => run(slaSweepAction())}>Run SLA sweep</button>
      {data.audit && <p className="mt-2 text-sm text-slate-400">
        Audit chain: {data.audit.entries} entries, {data.audit.intact ? 'intact ✓' : 'BROKEN ✗'}</p>}
    </section>
    <section className={section}><h2 className={heading}>Deterministic detection rules</h2>
      {data.rules.map((r) => (
        <div key={r.id} className="border-t border-panel-border py-1 text-sm">
          {r.code} · {r.kind} &gt; {r.threshold} · {r.baseSeverity} · SLA {r.slaHours}h
        </div>))}
      <div className="mt-3 flex flex-wrap gap-2">
        <input className={input} value={code} onChange={(e) => setCode(e.target.value)} aria-label="Rule code" />
        <select className={input} value={kind} onChange={(e) => setKind(e.target.value)}>
          {DETECTION_KINDS.map((k) => <option key={k}>{k}</option>)}
        </select>
        <input className={input} value={threshold} onChange={(e) => setThreshold(e.target.value)} aria-label="Threshold" />
        <button className={btn} onClick={() => run(ruleAction(code, kind, Number(threshold), 'MEDIUM', 24))}>Save rule</button>
        <input className={input} placeholder="Observed value" value={value} onChange={(e) => setValue(e.target.value)} />
        <button className={btn} onClick={() => run(evaluateAction(kind, 'Store', entity, Number(value), 'UI observation'))}>Evaluate observation</button>
      </div></section>
  </div>;
}

export function ReportingClient({ data }: {
  data: {
    coverage: Coverage | null; schedules: ReportSchedule[];
    staleCount: number | null; permissions: string[];
  };
}) {
  const { run, banner } = useRun();
  const [kpi, setKpi] = useState<string>('K12');
  const [components, setComponents] = useState('cogs=600\navgInventoryValue=300');
  const [period, setPeriod] = useState('2026-12');
  const cov = data.coverage;
  return <div>{banner}
    <section className={section}><h2 className={heading}>D8 KPI coverage — unfed named honestly</h2>
      {cov ? <>
        <p className="mb-2 text-sm">{cov.fed} fed · {cov.recorded} recorded · {cov.unfed.length} unfed of {cov.total} KPIs.
          {data.staleCount !== null && <> Stale snapshots: {data.staleCount}.</>}</p>
        <div className="max-h-64 overflow-y-auto text-sm">
          {cov.notes.map((n) => (
            <div key={n.kpi} className="border-t border-panel-border py-1">
              <strong>{n.kpi}</strong> {n.note}
            </div>))}
        </div></> : <p className="text-sm text-slate-400">Coverage unavailable (backend unreachable or no permission).</p>}
    </section>
    <section className={section}><h2 className={heading}>Named KPI compute (missing inputs named)</h2>
      <div className="flex flex-wrap items-start gap-2">
        <select className={input} value={kpi} onChange={(e) => setKpi(e.target.value)}>
          {NAMED_KPIS.map((k) => <option key={k}>{k}</option>)}
        </select>
        <textarea className={input} rows={3} value={components}
          onChange={(e) => setComponents(e.target.value)} aria-label="Components name=value per line" />
        <button className={btn} onClick={() => run(kpiComputeAction(kpi, components))}>Compute</button>
        <input className={input} value={period} onChange={(e) => setPeriod(e.target.value)} aria-label="Period" />
        <button className={btn} onClick={() => run(recomputeAction(period))}>Recompute period</button>
      </div></section>
    <section className={section}><h2 className={heading}>Report schedules (delivery intent; Integration sends in Slice 14)</h2>
      {data.schedules.map((s) => (
        <div key={s.id} className="border-t border-panel-border py-1 text-sm">
          {s.reportCode} · {s.cadence} · {s.recipientRole} · next {s.nextDueAt} · {s.lastIntentStatus}
        </div>))}
      <div className="mt-3 flex gap-2">
        <button className={btn} onClick={() => run(scheduleAction('R01', 'DAILY', 'STORE_MANAGER'))}>Schedule R01 daily</button>
        <button className={btn} onClick={() => run(runDueAction())}>Run due schedules</button>
      </div></section>
  </div>;
}

export function ProductionClient({ data }: {
  data: { capacity: CapacityRow[]; permissions: string[] };
}) {
  const { run, banner } = useRun();
  const [fg, setFg] = useState(''); const [demand, setDemand] = useState('100');
  const [wo, setWo] = useState(''); const [wc, setWc] = useState('');
  const [order, setOrder] = useState(''); const [store, setStore] = useState('');
  return <div>{banner}
    <section className={section}><h2 className={heading}>Capacity board</h2>
      {data.capacity.length === 0
        ? <p className="text-sm text-slate-400">No work centres yet.</p>
        : data.capacity.map((c) => (
          <div key={c.workCentreId} className="border-t border-panel-border py-1 text-sm">
            {c.code} {c.name} · load {c.loadPct}% ({c.requiredMinutes}/{c.availableMinutes} min)
            {c.overloaded && <span className="text-red-300"> OVERLOADED</span>}
          </div>))}
    </section>
    <section className={section}><h2 className={heading}>MRP explosion (BOM + demand, scrap, netting)</h2>
      <div className="flex flex-wrap gap-2">
        <input className={input} placeholder="FG SKU id" value={fg} onChange={(e) => setFg(e.target.value)} />
        <input className={input} placeholder="Demand qty" value={demand} onChange={(e) => setDemand(e.target.value)} />
        <button className={btn} onClick={() => run(mrpAction(fg, Number(demand)))}>Explode MRP</button>
      </div></section>
    <section className={section}><h2 className={heading}>Routing / WIP, subcontracting, costing</h2>
      <p className="mb-3 text-sm text-slate-400">Subcontracting uses the standard job-work shape — 17.8 still unconfirmed, flagged reversible.</p>
      <div className="flex flex-wrap gap-2">
        <input className={input} placeholder="Work order id" value={wo} onChange={(e) => setWo(e.target.value)} />
        <input className={input} placeholder="Work centre id" value={wc} onChange={(e) => setWc(e.target.value)} />
        <button className={btn} onClick={() => run(routingAction(wo, wc, 'Operation', 2))}>Add routing op</button>
        <button className={btn} onClick={() => run(costVarianceAction(wo, 1000, 1100, 100))}>Cost variance</button>
        <button className={btn} onClick={() => run(productionActualAction(wo, fg, '2026-12', Number(demand), `UI-${wo}`))}>Record actual</button>
        <input className={input} placeholder="Subcontract order id" value={order} onChange={(e) => setOrder(e.target.value)} />
        <input className={input} placeholder="Store id" value={store} onChange={(e) => setStore(e.target.value)} />
        <button className={btn} onClick={() => run(subcontractLegAction(order, 'MATERIAL_ISSUE', fg, store, Number(demand), 'CH-UI-1'))}>Issue material (challan)</button>
      </div></section>
  </div>;
}
