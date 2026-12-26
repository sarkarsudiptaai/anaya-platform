// Minimal inventory ops on Check stock: adjustment lifecycle
// (create → submit → approve → post, reject) + quarantine release.
// Live only; creator cannot approve own adjustment (backend rule).
'use client';
import { useState } from 'react';
import { useRouter } from 'next/navigation';
import Dashlet from '@/components/ui/Dashlet';
import StatusPill from '@/components/ui/StatusPill';
import type { ReasonCode, StockAdjustment } from '@/lib/inventory-api';
import {
  adjustmentStepAction, createAdjustmentAction, createReasonCodeAction,
  releaseQuarantineAction,
} from './ops-actions';

const inputCls = 'w-full rounded-md border border-panel-border bg-[#0b1220] px-3 py-2 text-sm text-white';
const labelCls = 'mb-1 block text-slate-400';
const btn = 'rounded-md border border-accent px-3 py-1 text-xs font-medium text-accent-soft disabled:opacity-50';

export default function StockOps({
  canWrite, storeId, storeName, skus, skuNames, adjustments, adjustmentsError,
  reasonCodes, quarantined,
}: {
  canWrite: boolean; storeId: string; storeName: string;
  skus: { id: string; name: string; skuCode: string }[];
  skuNames: Record<string, string>;
  adjustments: StockAdjustment[]; adjustmentsError: string | null;
  reasonCodes: ReasonCode[];
  quarantined: { skuId: string; skuName: string; quarantinedQty: number }[];
}) {
  const router = useRouter();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [form, setForm] = useState({ skuId: skus[0]?.id ?? '', qtyDelta: '', reasonCode: reasonCodes[0]?.code ?? '' });
  const [newReason, setNewReason] = useState({ code: '', description: '' });
  const [releaseQty, setReleaseQty] = useState<Record<string, string>>({});

  async function run(work: () => Promise<{ ok: boolean; error?: string; notice?: string }>) {
    setBusy(true); setError(null); setNotice(null);
    try {
      const r = await work();
      if (!r.ok) setError(r.error ?? 'Something went wrong.');
      else if (r.notice) setNotice(r.notice);
      router.refresh();
    } catch { setError('Could not reach the Anaya services.'); }
    finally { setBusy(false); }
  }

  return (
    <div className="space-y-4">
      {error && <div role="alert" className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">{error}</div>}
      {notice && <div role="status" className="rounded-lg border border-emerald-900 bg-emerald-950/60 px-4 py-3 text-sm text-emerald-200">{notice}</div>}
      <Dashlet title={`Stock adjustments · ${storeName}`} pill={{ label: `${adjustments.length} shown`, tone: 'neutral' }}>
        {!canWrite ? (
          <p className="text-sm text-slate-400">Adjustments and quarantine release need the inventory.write permission. You can still view stock above.</p>
        ) : (
          <>
            {reasonCodes.length === 0 ? (
              <div className="mb-3 rounded-lg border border-amber-500 bg-amber-500/10 px-3 py-2 text-sm text-amber-200">
                No ADJUSTMENT reason codes exist yet — create one first (the service refuses adjustments without one).
                <div className="mt-2 grid grid-cols-1 gap-2 sm:grid-cols-3">
                  <input aria-label="New reason code" placeholder="COUNT_CORRECTION" value={newReason.code}
                    onChange={(e) => setNewReason({ ...newReason, code: e.target.value })} className={inputCls} />
                  <input aria-label="Reason description" placeholder="Description" value={newReason.description}
                    onChange={(e) => setNewReason({ ...newReason, description: e.target.value })} className={inputCls} />
                  <button type="button" disabled={busy} className={btn}
                    onClick={() => run(() => createReasonCodeAction(newReason.code, newReason.description))}>
                    Create reason code
                  </button>
                </div>
              </div>
            ) : null}
            <div className="grid grid-cols-1 gap-2 sm:grid-cols-4">
              <label className="block text-sm sm:col-span-2"><span className={labelCls}>Product *</span>
                <select value={form.skuId} onChange={(e) => setForm({ ...form, skuId: e.target.value })} className={inputCls}>
                  <option value="">Choose product</option>
                  {skus.map((s) => <option key={s.id} value={s.id}>{s.name} ({s.skuCode})</option>)}
                </select></label>
              <label className="block text-sm"><span className={labelCls}>Qty change (+/−) *</span>
                <input type="number" step="any" value={form.qtyDelta} placeholder="e.g. -2 or 5"
                  onChange={(e) => setForm({ ...form, qtyDelta: e.target.value })} className={inputCls} /></label>
              <label className="block text-sm"><span className={labelCls}>Reason *</span>
                <select value={form.reasonCode} onChange={(e) => setForm({ ...form, reasonCode: e.target.value })} className={inputCls}>
                  <option value="">Choose reason</option>
                  {reasonCodes.map((r) => <option key={r.id} value={r.code}>{r.code}</option>)}
                </select></label>
            </div>
            <button type="button" disabled={busy || reasonCodes.length === 0}
              onClick={() => run(() => createAdjustmentAction({
                skuId: form.skuId, storeId, qtyDelta: Number(form.qtyDelta), reasonCode: form.reasonCode,
              }))}
              className="mt-3 rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50">
              {busy ? 'Saving…' : 'Create adjustment (DRAFT)'}
            </button>
            <p className="mt-2 text-sm text-slate-400">
              Flow: create → submit for approval → a different person approves → post (only posting moves stock).
            </p>
          </>
        )}
        {adjustmentsError ? <p className="mt-3 text-sm text-red-300">{adjustmentsError}</p> : null}
        {adjustments.length > 0 ? (
          <ul className="mt-3 divide-y divide-slate-800 text-sm">
            {adjustments.map((a) => (
              <li key={a.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <span>
                  <span className="font-semibold text-white">{skuNames[a.skuId] ?? a.skuId.slice(0, 8)}</span>
                  <span className="ml-2 text-slate-400">{a.qtyDelta > 0 ? '+' : ''}{a.qtyDelta} · {a.reasonCode}</span>
                  <span className="ml-2"><StatusPill tone={a.status === 'POSTED' ? 'green' : a.status === 'REJECTED' ? 'red' : 'amber'}>{a.status}</StatusPill></span>
                </span>
                {canWrite ? (
                  <span className="flex gap-2">
                    {a.status === 'DRAFT' && <button type="button" disabled={busy} className={btn} onClick={() => run(() => adjustmentStepAction(a.id, 'submit'))}>Submit for approval</button>}
                    {a.status === 'PENDING_APPROVAL' && <>
                      <button type="button" disabled={busy} className={btn} onClick={() => run(() => adjustmentStepAction(a.id, 'approve'))}>Approve</button>
                      <button type="button" disabled={busy} className="rounded-md border border-red-900 px-3 py-1 text-xs text-red-300 disabled:opacity-50" onClick={() => run(() => adjustmentStepAction(a.id, 'reject'))}>Reject</button>
                    </>}
                    {a.status === 'APPROVED' && <button type="button" disabled={busy} className={btn}
                      onClick={() => { if (window.confirm('Post this adjustment? Stock will move by the signed quantity.')) void run(() => adjustmentStepAction(a.id, 'post')); }}>
                      Post — move stock</button>}
                  </span>
                ) : null}
              </li>
            ))}
          </ul>
        ) : <p className="mt-3 text-sm text-slate-400">No adjustments for this store yet.</p>}
      </Dashlet>

      <Dashlet title="Quarantine release" pill={{ label: `${quarantined.length} held`, tone: quarantined.length ? 'amber' : 'neutral' }}>
        {quarantined.length === 0 ? (
          <p className="text-sm text-slate-400">Nothing is quarantined at {storeName}.</p>
        ) : (
          <ul className="divide-y divide-slate-800 text-sm">
            {quarantined.map((q) => (
              <li key={q.skuId} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <span><span className="font-semibold text-white">{q.skuName}</span>
                  <span className="ml-2 text-slate-400">{q.quarantinedQty} quarantined</span></span>
                {canWrite ? (
                  <span className="flex items-center gap-2">
                    <input type="number" min={0} step="any" aria-label={`Release quantity for ${q.skuName}`}
                      value={releaseQty[q.skuId] ?? String(q.quarantinedQty)}
                      onChange={(e) => setReleaseQty({ ...releaseQty, [q.skuId]: e.target.value })}
                      className="w-24 rounded-md border border-panel-border bg-[#0b1220] px-2 py-1 text-sm text-white" />
                    <button type="button" disabled={busy} className={btn}
                      onClick={() => run(() => releaseQuarantineAction({
                        skuId: q.skuId, storeId,
                        qty: Number(releaseQty[q.skuId] ?? q.quarantinedQty),
                      }))}>
                      Release to available
                    </button>
                  </span>
                ) : <span className="text-slate-400">Needs inventory.write</span>}
              </li>
            ))}
          </ul>
        )}
      </Dashlet>
    </div>
  );
}
