// GST workbench (Slice 12, S-E11.10 consolidated): summary from ledger
// snapshots, HSN summary, registrations, GSTR-1/3B generation + ARN,
// ITC claims + GSTR-2B matching, e-invoice/e-way placeholder queues
// (NOT_CONFIGURED until vendor freeze — nothing invented).
'use client';
import { useState, useTransition } from 'react';
import { useRouter } from 'next/navigation';
import {
  currentPeriod, inr, type EDocument, type Filing, type GstRegistration,
  type GstSummary, type HsnRow, type ItcClaim, type MismatchCase,
} from '@/lib/finance-shared';
import {
  eInvoiceCancelAction, eInvoiceRequestAction, eInvoiceRetryAction,
  eWayRequestAction, eligibilityAction, fileAction, generateAction,
  import2bAction, matchItcAction, registrationAction, resolveCaseAction,
  reverseItcAction, type GstActionResult,
} from './actions';

const input = 'rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn = 'rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';
const section = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const heading = 'mb-3 text-base font-semibold text-ink-strong';

export type GstData = {
  period: string; summary: GstSummary | null; hsn: HsnRow[];
  registrations: GstRegistration[]; filings: Filing[]; claims: ItcClaim[];
  reversalDue: ItcClaim[]; cases: MismatchCase[]; eInvoices: EDocument[];
  eWayBills: EDocument[]; permissions: string[];
};

export default function GstClient({ data }: { data: GstData }) {
  const router = useRouter();
  const [, start] = useTransition();
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const canWrite = data.permissions.includes('gst.write');
  const canFile = data.permissions.includes('gst.file');
  const canItc = data.permissions.includes('gst.itc.manage');
  const [period, setPeriod] = useState(data.period || currentPeriod());
  const [reg, setReg] = useState({ gstin: '', legalName: '', scheme: 'REGULAR', effectiveFrom: new Date().toISOString().slice(0, 10), isPrimary: true });
  const [arn, setArn] = useState('');
  const [json2b, setJson2b] = useState('[{"supplierGstin":"","invoiceNumber":"","invoiceDate":"2026-12-01","taxableValue":0,"cgst":0,"sgst":0,"igst":0,"cess":0,"importKey":""}]');
  const [doc, setDoc] = useState({ documentId: '', documentType: 'ORDER_INVOICE' });
  const run = (p: Promise<GstActionResult>) => start(async () => {
    const r = await p;
    setErr(r.ok ? null : r.error ?? 'Failed'); setMsg(r.ok ? r.note ?? 'Done' : null);
    if (r.ok) router.refresh();
  });
  const s = data.summary;
  const cards: [string, string][] = s ? [
    ['Taxable outward', inr(s.taxableOutward)], ['CGST', inr(s.cgstOut)], ['SGST', inr(s.sgstOut)],
    ['IGST', inr(s.igstOut)], ['Cess', inr(s.cessOut)], ['Credit notes tax', inr(s.creditNoteTax)],
    ['Output tax', inr(s.outputTax)], ['ITC claimed', inr(s.itcClaimed)], ['ITC reversed', inr(s.itcReversed)],
    ['Net ITC', inr(s.netItc)], ['Net payable', inr(s.netPayable)], ['ITC carried forward', inr(s.itcCarriedForward)],
    ['Ledger entries', String(s.ledgerEntries)], ['Open mismatch cases', String(s.openMismatchCases)],
  ] : [];
  return <div>
    {err && <div role="alert" className="mb-4 rounded-lg border border-red-500 bg-red-500/10 px-4 py-2 text-sm text-red-300">{err}</div>}
    {msg && <div role="status" className="mb-4 rounded-lg border border-teal-500 bg-teal-500/10 px-4 py-2 text-sm text-teal-200">{msg}</div>}
    <div className="mb-4 flex flex-wrap items-center gap-2">
      <label className="text-sm text-slate-300" htmlFor="gst-period">Period</label>
      <input id="gst-period" className={input} value={period} onChange={(e) => setPeriod(e.target.value)} />
      <button className={btn} onClick={() => router.push(`/app/gst?period=${period}`)}>Load period</button>
    </div>

    <section className={section}><h2 className={heading}>GST summary — {data.period}</h2>
      {s ? <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-5">
        {cards.map(([k, v]) => <div key={k} className="rounded-lg border border-panel-border p-3">
          <div className="text-xs text-slate-400">{k}</div><div className="text-lg font-semibold text-ink-strong">{v}</div></div>)}
      </div> : <p className="text-sm text-slate-400">No summary — backend unreachable or no permission.</p>}
    </section>

    <section className={section}><h2 className={heading}>HSN summary</h2>
      <div className="overflow-x-auto"><table className="w-full text-sm">
        <thead><tr className="text-left text-slate-400"><th className="py-1 pr-3">HSN</th><th className="pr-3">Rate</th><th className="pr-3">Qty</th><th className="pr-3">Taxable</th><th className="pr-3">CGST</th><th className="pr-3">SGST</th><th className="pr-3">IGST</th><th>Cess</th></tr></thead>
        <tbody>{data.hsn.map((h, i) => <tr key={i} className="border-t border-panel-border">
          <td className="py-1 pr-3">{h.hsnCode}</td><td className="pr-3">{h.taxRate}%</td><td className="pr-3">{h.qty}</td>
          <td className="pr-3">{inr(h.taxableValue)}</td><td className="pr-3">{inr(h.cgst)}</td>
          <td className="pr-3">{inr(h.sgst)}</td><td className="pr-3">{inr(h.igst)}</td><td>{inr(h.cess)}</td></tr>)}</tbody>
      </table></div>
    </section>

    <section className={section}><h2 className={heading}>GST registrations</h2>
      {canWrite && <div className="mb-3 flex flex-wrap gap-2">
        <input aria-label="GSTIN" className={input} placeholder="GSTIN (15 chars)" value={reg.gstin} onChange={(e) => setReg({ ...reg, gstin: e.target.value })} />
        <input aria-label="Legal name" className={input} placeholder="Legal name" value={reg.legalName} onChange={(e) => setReg({ ...reg, legalName: e.target.value })} />
        <select aria-label="Scheme" className={input} value={reg.scheme} onChange={(e) => setReg({ ...reg, scheme: e.target.value })}>
          <option>REGULAR</option><option>COMPOSITION</option></select>
        <input aria-label="Effective from" type="date" className={input} value={reg.effectiveFrom} onChange={(e) => setReg({ ...reg, effectiveFrom: e.target.value })} />
        <button className={btn} onClick={() => run(registrationAction(reg))}>Add registration</button>
      </div>}
      <ul className="text-sm">{data.registrations.map((r) => <li key={r.id} className="border-t border-panel-border py-1">
        {r.gstin} · state {r.stateCode} · {r.legalName} · {r.scheme} · {r.status}{r.isPrimary ? ' · primary' : ''}</li>)}</ul>
    </section>

    <section className={section}><h2 className={heading}>GSTR-1 / GSTR-3B</h2>
      {canWrite && <div className="mb-3 flex flex-wrap gap-2">
        <button className={btn} onClick={() => run(generateAction('GSTR1', period))}>Generate GSTR-1</button>
        <button className={btn} onClick={() => run(generateAction('GSTR3B', period))}>Generate GSTR-3B</button>
        <input aria-label="ARN" className={input} placeholder="ARN (after portal filing)" value={arn} onChange={(e) => setArn(e.target.value)} />
      </div>}
      <ul className="text-sm">{data.filings.map((f) => <li key={f.id} className="border-t border-panel-border py-1">
        <span>{f.returnType} · {f.period} · {f.status}{f.arn ? ` · ARN ${f.arn}` : ''}</span>
        {f.validationErrors.length > 0 && <div className="text-xs text-amber-300">{f.validationErrors.join('; ')}</div>}
        {canFile && f.status !== 'FILED' && <button className={`${btn} ml-2`} onClick={() => run(fileAction(f.id, arn))}>Mark filed</button>}
      </li>)}</ul>
      <p className="mt-2 text-xs text-slate-400">Generation + JSON export are in Anaya; portal filing itself is external — ARN is recorded here, filed returns are immutable.</p>
    </section>

    <section className={section}><h2 className={heading}>ITC claims — {data.period}</h2>
      <ul className="text-sm">{data.claims.map((c) => <li key={c.id} className="flex flex-wrap items-center gap-2 border-t border-panel-border py-1">
        <span>{c.supplierGstin ?? '—'} · {c.invoiceNumber ?? '—'} · {inr(c.itcAmount)} · {c.status} · {c.eligibility}
          {c.reversalDueOn ? ` · 180-day due ${c.reversalDueOn}` : ''}{c.reversalReason ? ` · ${c.reversalReason}` : ''}</span>
        {canItc && c.status === 'CLAIMED' && <>
          <button className={btn} onClick={() => run(eligibilityAction(c.id, 'BLOCKED'))}>Block</button>
          <button className={btn} onClick={() => run(reverseItcAction(c.id, 'Reversed from GST workbench'))}>Reverse</button></>}
      </li>)}</ul>
      {data.reversalDue.length > 0 && <p className="mt-2 text-sm text-amber-300">
        {data.reversalDue.length} claim(s) past the 180-day supplier-payment rule — reversal due.</p>}
    </section>

    <section className={section}><h2 className={heading}>GSTR-2B import & ITC matching</h2>
      {canItc && <div className="mb-3">
        <textarea aria-label="GSTR-2B rows JSON" className={`${input} w-full`} rows={3} value={json2b} onChange={(e) => setJson2b(e.target.value)} />
        <div className="mt-2 flex gap-2">
          <button className={btn} onClick={() => run(import2bAction(period, json2b))}>Import 2B rows</button>
          <button className={btn} onClick={() => run(matchItcAction(period))}>Run ITC match</button>
        </div></div>}
      <ul className="text-sm">{data.cases.map((c) => <li key={c.id} className="flex flex-wrap items-center gap-2 border-t border-panel-border py-1">
        <span>{c.supplierGstin} · {c.invoiceNumber} · diff {inr(c.differenceAmount)} · {c.reason} · {c.status}</span>
        {canItc && c.status === 'OPEN' && <>
          <button className={btn} onClick={() => run(resolveCaseAction(c.id, false))}>Resolve</button>
          <button className={btn} onClick={() => run(resolveCaseAction(c.id, true))}>Accept</button></>}
      </li>)}</ul>
    </section>

    <section className={section}><h2 className={heading}>E-invoice / e-way placeholder queues</h2>
      <p className="mb-3 text-sm text-slate-400">Provider NOT_CONFIGURED until the vendor freeze — documents queue with payload only; no portal behaviour is invented.</p>
      {canWrite && <div className="mb-3 flex flex-wrap gap-2">
        <input aria-label="Document ID" className={input} placeholder="Document ID" value={doc.documentId} onChange={(e) => setDoc({ ...doc, documentId: e.target.value })} />
        <input aria-label="Document type" className={input} value={doc.documentType} onChange={(e) => setDoc({ ...doc, documentType: e.target.value })} />
        <button className={btn} onClick={() => run(eInvoiceRequestAction(doc.documentId, doc.documentType))}>Queue e-invoice</button>
        <button className={btn} onClick={() => run(eWayRequestAction(doc.documentId, doc.documentType))}>Queue e-way bill</button>
      </div>}
      <ul className="text-sm">
        {data.eInvoices.map((d) => <li key={d.id} className="flex flex-wrap items-center gap-2 border-t border-panel-border py-1">
          <span>E-invoice {d.documentId} · {d.status} · {d.providerStatus} · retries {d.retryCount}{d.providerError ? ` · ${d.providerError}` : ''}</span>
          {canWrite && <><button className={btn} onClick={() => run(eInvoiceRetryAction(d.id))}>Retry</button>
          <button className={btn} onClick={() => run(eInvoiceCancelAction(d.id))}>Cancel</button></>}
        </li>)}
        {data.eWayBills.map((d) => <li key={d.id} className="border-t border-panel-border py-1">
          E-way {d.documentId} · {d.status} · {d.providerStatus} · retries {d.retryCount}{d.providerError ? ` · ${d.providerError}` : ''}</li>)}
      </ul>
    </section>
  </div>;
}
