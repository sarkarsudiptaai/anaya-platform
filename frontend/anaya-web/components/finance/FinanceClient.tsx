// Finance books workbench (Slice 12, S-E11.3 consolidated): simple
// traditional books — day book, registers, expenses, AP/AR ageing,
// payment proposals, bank recon, gift cards, periods, failed postings,
// accounting import/export. Not accounting software (Babi steering).
'use client';
import { useState, useTransition } from 'react';
import { useRouter } from 'next/navigation';
import {
  AGEING_BUCKETS, EXPORT_DATASETS, IMPORT_TYPES, currentPeriod, entryTotals, inr,
  openPayables, partyLabel, payableOutstanding,
  type AccountMapping, type Ageing, type BooksSummary, type DayBookEntry,
  type Expense, type GiftCard, type ImportLog, type Payable,
  type PaymentProposal, type Period, type PostingFailure, type Receivable,
  type StatementLine,
} from '@/lib/finance-shared';
import { sectionErrorMessage, type SectionError } from '@/lib/orders-shared';
import {
  expenseAction, exportAction, failureResolveAction, giftCardIssueAction,
  giftCardRedeemAction, importAction, mappingAction, periodAction,
  proposalCreateAction, proposalDecideAction, proposalExecuteAction,
  statementAutoMatchAction, statementImportAction, type FinanceActionResult,
} from './actions';

const input = 'rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn = 'rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';
const section = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const heading = 'mb-3 text-base font-semibold text-ink-strong';
const today = () => new Date().toISOString().slice(0, 10);

export type FinanceData = {
  summary: BooksSummary | null; dayBook: DayBookEntry[]; salesRegister: DayBookEntry[];
  purchaseRegister: DayBookEntry[]; periods: Period[]; expenses: Expense[];
  giftCards: GiftCard[]; ageingAr: Ageing | null; ageingAp: Ageing | null;
  proposals: PaymentProposal[]; statementLines: StatementLine[];
  failures: PostingFailure[]; mappings: AccountMapping[]; importLogs: ImportLog[];
  payables: Payable[]; receivables: Receivable[];
  supplierNames: Record<string, string>; b2bNames: Record<string, string>;
  permissions: string[];
  errors: Record<string, SectionError>;
};

function SectionErrorNote({ error, what, permission = 'finance.read' }: {
  error: SectionError; what: string; permission?: string;
}) {
  const message = sectionErrorMessage(error, what, permission);
  if (!message) return null;
  return <p role="status" className="mb-3 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">{message}</p>;
}

function Entries({ entries }: { entries: DayBookEntry[] }) {
  if (!entries.length) return <p className="text-sm text-slate-400">No entries this month yet.</p>;
  return <div className="overflow-x-auto"><table className="w-full text-sm">
    <thead><tr className="text-left text-slate-400"><th className="py-1 pr-3">Date</th><th className="pr-3">Entry</th><th className="pr-3">Source</th><th className="pr-3">Lines</th><th className="text-right">Debit</th><th className="text-right">Credit</th></tr></thead>
    <tbody>{entries.slice(0, 50).map((e) => { const t = entryTotals(e); return (
      <tr key={e.id} className="border-t border-panel-border align-top">
        <td className="py-1 pr-3 whitespace-nowrap">{e.entryDate}</td>
        <td className="pr-3">{e.entryNumber}<div className="text-xs text-slate-400">{e.narration ?? ''}</div></td>
        <td className="pr-3">{e.sourceType}</td>
        <td className="pr-3 text-xs">{e.lines.map((l, i) => <div key={i}>{l.accountCode} {l.debit ? `Dr ${inr(l.debit)}` : `Cr ${inr(l.credit)}`}</div>)}</td>
        <td className="text-right">{inr(t.debit)}</td><td className="text-right">{inr(t.credit)}{t.balanced ? '' : ' ⚠'}</td>
      </tr>); })}</tbody></table></div>;
}

export default function FinanceClient({ data }: { data: FinanceData }) {
  const router = useRouter();
  const [, start] = useTransition();
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const canWrite = data.permissions.includes('finance.write');
  const canApprove = data.permissions.includes('finance.payment.approve');
  const canPeriod = data.permissions.includes('finance.period.manage');
  const canExport = data.permissions.includes('finance.export');
  const [exp, setExp] = useState({ category: '', amount: '', method: 'CASH', expenseDate: today(), note: '' });
  const [gc, setGc] = useState({ code: '', amount: '', method: 'CASH' });
  const [period, setPeriodInput] = useState(currentPeriod());
  const [prop, setProp] = useState({ payableId: '', grossAmount: '', tdsAmount: '0', method: 'BANK' });
  const [stmtJson, setStmtJson] = useState('[{"statementDate":"' + today() + '","amount":0,"reference":"","importKey":""}]');
  const [map, setMap] = useState({ anayaCode: 'SALES', externalCode: '', externalName: '' });
  const [dataset, setDataset] = useState<string>('sales-register');
  const [format, setFormat] = useState('csv');
  const [importType, setImportType] = useState<string>('opening-balances');
  const [idem, setIdem] = useState('');
  const [importJson, setImportJson] = useState('[{"accountCode":"CASH","debit":"0","credit":"0"}]');

  const run = (p: Promise<FinanceActionResult>) => start(async () => {
    const r = await p;
    setErr(r.ok ? null : r.error ?? 'Failed'); setMsg(r.ok ? r.note ?? 'Done' : null);
    if (r.download) {
      const url = URL.createObjectURL(new Blob([r.download.text], { type: 'text/plain' }));
      const a = document.createElement('a'); a.href = url; a.download = r.download.name; a.click();
      URL.revokeObjectURL(url);
    }
    if (r.ok) router.refresh();
  });
  const s = data.summary;
  const cards: [string, string][] = s ? [
    ['Sales (net)', inr(s.sales)], ['Purchases', inr(s.purchases)], ['Expenses', inr(s.expenses)],
    ['COGS', inr(s.cogs)], ['Cash', inr(s.cashBalance)], ['Bank + clearing', inr(s.bankBalance)],
    ['GST output', inr(s.gstOutput)], ['GST input (ITC)', inr(s.gstInput)],
    ['Payables due', inr(s.payablesOutstanding)], ['Receivables due', inr(s.receivablesOutstanding)],
    ['Gift-card liability', inr(s.giftCardLiability)], ['Loyalty liability', inr(s.loyaltyLiability)],
    ['Failed postings', String(s.openPostingFailures)], ['Unmatched bank lines', String(s.unmatchedStatementLines)],
    ['Settlement queue', String(s.settlementQueueOpen)],
  ] : [];
  return <div>
    {err && <div role="alert" className="mb-4 rounded-lg border border-red-500 bg-red-500/10 px-4 py-2 text-sm text-red-300">{err}</div>}
    {msg && <div role="status" className="mb-4 rounded-lg border border-teal-500 bg-teal-500/10 px-4 py-2 text-sm text-teal-200">{msg}</div>}
    <section className={section}><h2 className={heading}>This month at a glance</h2>
      {s ? <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-5">
        {cards.map(([k, v]) => <div key={k} className="rounded-lg border border-panel-border p-3">
          <div className="text-xs text-slate-400">{k}</div><div className="text-lg font-semibold text-ink-strong">{v}</div></div>)}
      </div> : <p className="text-sm text-slate-400">No summary — backend unreachable or no permission.</p>}
    </section>

    <section className={section}><h2 className={heading}>Day book / cash book</h2>
      <SectionErrorNote error={data.errors.dayBook} what="the day book" /><Entries entries={data.dayBook} /></section>
    <section className={section}><h2 className={heading}>Sales register</h2>
      <SectionErrorNote error={data.errors.sales} what="the sales register" /><Entries entries={data.salesRegister} /></section>
    <section className={section}><h2 className={heading}>Purchase register</h2>
      <SectionErrorNote error={data.errors.purchase} what="the purchase register" /><Entries entries={data.purchaseRegister} /></section>

    <section className={section}><h2 className={heading}>Expenses</h2>
      <SectionErrorNote error={data.errors.expenses} what="expenses" />
      {canWrite && <div className="mb-3 flex flex-wrap gap-2">
        <input aria-label="Category" className={input} placeholder="Category (RENT…)" value={exp.category} onChange={(e) => setExp({ ...exp, category: e.target.value })} />
        <input aria-label="Amount" className={input} placeholder="Amount ₹" inputMode="decimal" value={exp.amount} onChange={(e) => setExp({ ...exp, amount: e.target.value })} />
        <select aria-label="Method" className={input} value={exp.method} onChange={(e) => setExp({ ...exp, method: e.target.value })}>
          {['CASH','UPI','BANK','CARD'].map((m) => <option key={m}>{m}</option>)}</select>
        <input aria-label="Date" type="date" className={input} value={exp.expenseDate} onChange={(e) => setExp({ ...exp, expenseDate: e.target.value })} />
        <input aria-label="Note" className={input} placeholder="Note" value={exp.note} onChange={(e) => setExp({ ...exp, note: e.target.value })} />
        <button className={btn} onClick={() => run(expenseAction({ ...exp, amount: Number(exp.amount) }))}>Record expense</button>
      </div>}
      <ul className="text-sm">{data.expenses.map((e) => <li key={e.id} className="border-t border-panel-border py-1">
        {e.expenseDate} · {e.category} · {inr(e.amount)} · {e.method}{e.note ? ` · ${e.note}` : ''}</li>)}</ul>
    </section>

    {([['Receivables ageing (udhaar / B2B)', data.ageingAr, data.errors.ageingAr, data.b2bNames],
       ['Payables ageing (suppliers)', data.ageingAp, data.errors.ageingAp, data.supplierNames]] as const).map(([title, ageing, ageingError, names]) => (
      <section key={title} className={section}><h2 className={heading}>{title}</h2>
        <SectionErrorNote error={ageingError} what={title} />
        {ageing ? <div>
          <div className="mb-2 flex flex-wrap gap-2 text-sm">{AGEING_BUCKETS.map((b) =>
            <span key={b} className="rounded-lg border border-panel-border px-2 py-1">{b}: {inr((ageing as Ageing).buckets[b] ?? 0)}</span>)}</div>
          <div className="overflow-x-auto"><table className="w-full text-sm"><tbody>
            {(ageing as Ageing).rows.slice(0, 50).map((r) => <tr key={r.id} className="border-t border-panel-border">
              <td className="py-1 pr-3">{partyLabel(r.partyId, names)}</td><td className="pr-3">Due {r.dueDate}</td>
              <td className="pr-3">{r.bucket}</td><td className="pr-3">{r.status}</td>
              <td className="text-right">{inr(r.outstanding)} of {inr(r.amount)}</td></tr>)}
          </tbody></table></div></div> : <p className="text-sm text-slate-400">Unavailable.</p>}
      </section>))}

    <section className={section}><h2 className={heading}>Payables (suppliers)</h2>
      <SectionErrorNote error={data.errors.payables} what="payables" />
      <SectionErrorNote error={data.errors.suppliers} what="supplier names" permission="procurement.read" />
      {!data.errors.payables && data.payables.length === 0
        ? <p className="text-sm text-slate-400">No payables yet.</p>
        : <div className="overflow-x-auto"><table className="w-full text-sm">
            <thead><tr className="text-left text-slate-400"><th className="py-1 pr-3">Supplier</th><th className="pr-3">Due</th><th className="pr-3">Status</th><th className="text-right">Outstanding</th><th className="text-right">Amount</th></tr></thead>
            <tbody>{data.payables.map((p) => <tr key={p.id} className="border-t border-panel-border">
              <td className="py-1 pr-3">{partyLabel(p.supplierId, data.supplierNames)}</td>
              <td className="pr-3">{p.dueDate}</td><td className="pr-3">{p.status}</td>
              <td className="text-right">{inr(payableOutstanding(p, data.ageingAp))}</td>
              <td className="text-right">{inr(p.amount)}</td></tr>)}</tbody>
          </table></div>}
    </section>

    <section className={section}><h2 className={heading}>Receivables (B2B customers)</h2>
      <SectionErrorNote error={data.errors.receivables} what="receivables" />
      <SectionErrorNote error={data.errors.b2bCustomers} what="B2B customer names" permission="orders.read" />
      {!data.errors.receivables && data.receivables.length === 0
        ? <p className="text-sm text-slate-400">No receivables yet.</p>
        : <div className="overflow-x-auto"><table className="w-full text-sm">
            <thead><tr className="text-left text-slate-400"><th className="py-1 pr-3">Customer</th><th className="pr-3">Due</th><th className="pr-3">Status</th><th className="text-right">Amount</th></tr></thead>
            <tbody>{data.receivables.map((r) => <tr key={r.id} className="border-t border-panel-border">
              <td className="py-1 pr-3">{r.b2bCustomerId
                ? partyLabel(r.b2bCustomerId, data.b2bNames)
                : 'No B2B party on record'}</td>
              <td className="pr-3">{r.dueDate}</td><td className="pr-3">{r.status}</td>
              <td className="text-right">{inr(r.amount)}</td></tr>)}</tbody>
          </table></div>}
    </section>

    <section className={section}><h2 className={heading}>Supplier payment proposals (maker–checker)</h2>
      <SectionErrorNote error={data.errors.proposals} what="payment proposals" />
      {canWrite && <div className="mb-3 flex flex-wrap gap-2">
        <select aria-label="Open payable" className={input} value={prop.payableId}
          onChange={(e) => {
            const picked = openPayables(data.payables, data.ageingAp)
              .find((x) => x.payable.id === e.target.value);
            setProp({ ...prop, payableId: e.target.value,
              grossAmount: picked ? String(picked.outstanding) : prop.grossAmount });
          }}>
          <option value="">Pick an open payable</option>
          {openPayables(data.payables, data.ageingAp).map(({ payable, outstanding }) => (
            <option key={payable.id} value={payable.id}>
              {partyLabel(payable.supplierId, data.supplierNames)} · due {payable.dueDate} · outstanding {inr(outstanding)} · {payable.status}
            </option>
          ))}
        </select>
        <input aria-label="Gross amount" className={input} placeholder="Gross ₹" value={prop.grossAmount} onChange={(e) => setProp({ ...prop, grossAmount: e.target.value })} />
        <input aria-label="TDS amount" className={input} placeholder="TDS ₹" value={prop.tdsAmount} onChange={(e) => setProp({ ...prop, tdsAmount: e.target.value })} />
        <select aria-label="Proposal method" className={input} value={prop.method} onChange={(e) => setProp({ ...prop, method: e.target.value })}>
          {['BANK','UPI','CASH','CARD'].map((m) => <option key={m}>{m}</option>)}</select>
        <button className={btn} disabled={!prop.payableId} onClick={() => run(proposalCreateAction({ payableId: prop.payableId, grossAmount: Number(prop.grossAmount), tdsAmount: Number(prop.tdsAmount), method: prop.method }))}>Propose payment</button>
      </div>}
      {canWrite && !data.errors.payables
        && openPayables(data.payables, data.ageingAp).length === 0
        ? <p className="mb-3 text-sm text-slate-400">No open payables to propose against.</p>
        : null}
      <ul className="text-sm">{data.proposals.map((p) => <li key={p.id} className="flex flex-wrap items-center gap-2 border-t border-panel-border py-1">
        <span>{partyLabel(data.payables.find((x) => x.id === p.payableId)?.supplierId ?? null, data.supplierNames)} · {p.status} · gross {inr(p.grossAmount)} · TDS {inr(p.tdsAmount)} · net {inr(p.netAmount)} · {p.method}</span>
        {canApprove && p.status === 'PROPOSED' && <>
          <button className={btn} onClick={() => run(proposalDecideAction(p.id, true))}>Approve</button>
          <button className={btn} onClick={() => run(proposalDecideAction(p.id, false))}>Reject</button></>}
        {canApprove && p.status === 'APPROVED' &&
          <button className={btn} onClick={() => run(proposalExecuteAction(p.id))}>Execute</button>}
      </li>)}</ul>
    </section>

    <section className={section}><h2 className={heading}>Bank / cash reconciliation</h2>
      <SectionErrorNote error={data.errors.statementLines} what="statement lines" />
      {canWrite && <div className="mb-3">
        <textarea aria-label="Statement lines JSON" className={`${input} w-full`} rows={3} value={stmtJson} onChange={(e) => setStmtJson(e.target.value)} />
        <div className="mt-2 flex gap-2">
          <button className={btn} onClick={() => run(statementImportAction(stmtJson))}>Import statement lines</button>
          <button className={btn} onClick={() => run(statementAutoMatchAction())}>Auto-match</button>
        </div></div>}
      <ul className="text-sm">{data.statementLines.map((l) => <li key={l.id} className="border-t border-panel-border py-1">
        {l.statementDate} · {inr(l.amount)} · {l.reference ?? '—'} · {l.status}{l.matchNote ? ` · ${l.matchNote}` : ''}</li>)}</ul>
    </section>

    <section className={section}><h2 className={heading}>Gift cards</h2>
      <SectionErrorNote error={data.errors.giftCards} what="gift cards" />
      {canWrite && <div className="mb-3 flex flex-wrap gap-2">
        <input aria-label="Gift card code" className={input} placeholder="Code" value={gc.code} onChange={(e) => setGc({ ...gc, code: e.target.value })} />
        <input aria-label="Gift card amount" className={input} placeholder="Amount ₹" value={gc.amount} onChange={(e) => setGc({ ...gc, amount: e.target.value })} />
        <button className={btn} onClick={() => run(giftCardIssueAction({ ...gc, amount: Number(gc.amount) }))}>Issue</button>
        <button className={btn} onClick={() => run(giftCardRedeemAction(gc.code, Number(gc.amount)))}>Redeem</button>
      </div>}
      <ul className="text-sm">{data.giftCards.map((g) => <li key={g.id} className="border-t border-panel-border py-1">
        {g.code} · balance {inr(g.balance)} of {inr(g.issuedAmount)} · {g.status}</li>)}</ul>
    </section>

    <section className={section}><h2 className={heading}>Periods</h2>
      <SectionErrorNote error={data.errors.periods} what="periods" />
      {canPeriod && <div className="mb-3 flex flex-wrap gap-2">
        <input aria-label="Period" className={input} value={period} onChange={(e) => setPeriodInput(e.target.value)} />
        {['close','reopen','lock'].map((a) => <button key={a} className={btn} onClick={() => run(periodAction(period, a))}>{a}</button>)}
      </div>}
      <ul className="text-sm">{data.periods.map((p) => <li key={p.id} className="border-t border-panel-border py-1">{p.period} · {p.status}</li>)}</ul>
      <p className="mt-2 text-xs text-slate-400">Closed/locked periods refuse back-dated postings; failures land in the queue below.</p>
    </section>

    <section className={section}><h2 className={heading}>Failed postings queue</h2>
      <SectionErrorNote error={data.errors.failures} what="failed postings" />
      {data.failures.length === 0 ? <p className="text-sm text-slate-400">Nothing cased. Unknown cost, missing tenders and closed periods appear here instead of silent zeros.</p>
      : <ul className="text-sm">{data.failures.map((f) => <li key={f.id} className="flex flex-wrap items-center gap-2 border-t border-panel-border py-1">
          <span>{f.sourceType} · {f.reason} · retries {f.retryCount} · {f.status}</span>
          {canWrite && f.status === 'OPEN' && <>
            <button className={btn} onClick={() => run(failureResolveAction(f.id, false))}>Resolve</button>
            <button className={btn} onClick={() => run(failureResolveAction(f.id, true))}>Ignore</button></>}
        </li>)}</ul>}
    </section>

    <section className={section}><h2 className={heading}>Accounting import / export point</h2>
      <SectionErrorNote error={data.errors.mappings} what="account mappings" />
      <SectionErrorNote error={data.errors.importLogs} what="import logs" />
      <p className="mb-3 text-sm text-slate-400">Vendor-neutral CSV/JSON for external accounting software / CA. Anaya keeps the simple books; export aligns codes via mappings below.</p>
      <div className="mb-3 flex flex-wrap gap-2">
        <input aria-label="Anaya code" className={input} value={map.anayaCode} onChange={(e) => setMap({ ...map, anayaCode: e.target.value })} />
        <input aria-label="External code" className={input} placeholder="External code" value={map.externalCode} onChange={(e) => setMap({ ...map, externalCode: e.target.value })} />
        <input aria-label="External name" className={input} placeholder="External name" value={map.externalName} onChange={(e) => setMap({ ...map, externalName: e.target.value })} />
        {canWrite && <button className={btn} onClick={() => run(mappingAction(map))}>Save mapping</button>}
      </div>
      <ul className="mb-3 text-sm">{data.mappings.map((m) => <li key={m.id}>{m.anayaCode} → {m.externalCode}{m.externalName ? ` (${m.externalName})` : ''}</li>)}</ul>
      {canExport && <div className="mb-3 flex flex-wrap gap-2">
        <select aria-label="Dataset" className={input} value={dataset} onChange={(e) => setDataset(e.target.value)}>
          {EXPORT_DATASETS.map((d) => <option key={d}>{d}</option>)}</select>
        <select aria-label="Format" className={input} value={format} onChange={(e) => setFormat(e.target.value)}>
          <option>csv</option><option>json</option></select>
        <button className={btn} onClick={() => run(exportAction(dataset, format))}>Download export</button>
      </div>}
      {canWrite && <div>
        <div className="mb-2 flex flex-wrap gap-2">
          <select aria-label="Import type" className={input} value={importType} onChange={(e) => setImportType(e.target.value)}>
            {IMPORT_TYPES.map((t) => <option key={t}>{t}</option>)}</select>
          <input aria-label="Idempotency key" className={input} placeholder="Idempotency key" value={idem} onChange={(e) => setIdem(e.target.value)} />
          <button className={btn} onClick={() => run(importAction(importType, idem, importJson))}>Import</button>
        </div>
        <textarea aria-label="Import rows JSON" className={`${input} w-full`} rows={3} value={importJson} onChange={(e) => setImportJson(e.target.value)} />
      </div>}
      <ul className="mt-3 text-sm">{data.importLogs.map((l) => <li key={l.id} className="border-t border-panel-border py-1">
        {l.importType} · key {l.idempotencyKey} · accepted {l.rowsAccepted}/{l.rowsReceived} · rejected {l.rowsRejected}</li>)}</ul>
    </section>
  </div>;
}
