// Slice B pricing extras: promotions, discount rules, price-change
// approval flow, effective-price + history view. Live only, draft-
// persisted forms, writes gated on pricing.write.
'use client';
import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { useRouter } from 'next/navigation';
import type { Sku } from '@/lib/api';
import type {
  DiscountRule, EffectivePrice, PriceChangeRequest, PriceHistory,
  PriceList, Promotion, PromotionSku,
} from '@/lib/pricing-api';
import { useFormDraft } from '@/lib/draft';
import {
  activateDiscountRuleAction, addPromotionSkuAction, applyPriceChangeAction,
  approvePriceChangeAction, createDiscountRuleAction, createPromotionAction,
  effectivePriceAction, loadDiscountRulesAction, loadPendingPriceChangesAction,
  loadPromotionSkusAction, loadPromotionsAction, promotionVerbAction,
  rejectPriceChangeAction, requestPriceChangeAction, type PricingExtrasResult,
} from './extras-actions';

const input = 'min-h-[44px] w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn = 'min-h-[44px] rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';
const sec = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const head = 'mb-3 text-base font-semibold text-ink-strong';
function F({ label, children }: { label: string; children: ReactNode }) {
  return <label className="flex flex-col gap-1 text-xs text-slate-400">{label}{children}</label>;
}

export default function PricingExtras({
  canWrite, skus, priceLists, stores,
}: {
  canWrite: boolean; skus: Sku[]; priceLists: PriceList[];
  stores: { id: string; name: string }[];
}) {
  const router = useRouter();
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [promotions, setPromotions] = useState<Promotion[]>([]);
  const [promoSkus, setPromoSkus] = useState<Record<string, PromotionSku[]>>({});
  const [rules, setRules] = useState<DiscountRule[]>([]);
  const [pending, setPending] = useState<PriceChangeRequest[]>([]);
  const [effective, setEffective] = useState<EffectivePrice | null>(null);
  const [history, setHistory] = useState<PriceHistory[]>([]);

  const [promo, setPromo, clearPromo] = useFormDraft('pricing-promotion', {
    code: '', name: '', promotionType: '', startsAt: '', endsAt: '',
    percentOff: '', thresholdAmount: '', amountOff: '', buyQty: '', getQty: '', stackable: false,
  });
  const [promoSku, setPromoSku, clearPromoSku] = useFormDraft('pricing-promotion-sku',
    { promotionId: '', skuId: '', discountType: 'PERCENT', value: '' });
  const [rule, setRule, clearRule] = useFormDraft('pricing-discount-rule', {
    code: '', name: '', discountType: 'PERCENT', value: '',
    maxDiscountAmount: '', validFrom: '', validTo: '',
  });
  const [change, setChange, clearChange] = useFormDraft('pricing-price-change',
    { skuId: '', newPrice: '', reason: '', marginCheckPassed: false });
  const [applyList, setApplyList] = useState<Record<string, string>>({});
  const [lookup, setLookup] = useState({ skuId: skus[0]?.id ?? '', storeId: '' });

  const refresh = useCallback(async () => {
    const [p, r, pc] = await Promise.all([
      loadPromotionsAction(), loadDiscountRulesAction(), loadPendingPriceChangesAction(),
    ]);
    if (p.ok && p.data) setPromotions(p.data);
    if (r.ok && r.data) setRules(r.data);
    if (pc.ok && pc.data) setPending(pc.data);
    const firstError = [p, r, pc].find((x) => !x.ok);
    if (firstError) setError(firstError.error ?? 'Pricing extras could not be loaded.');
  }, []);
  useEffect(() => { const id = setTimeout(() => void refresh(), 0); return () => clearTimeout(id); }, [refresh]);

  async function run<T>(work: () => Promise<PricingExtrasResult<T>>, clear?: () => void) {
    setBusy(true); setError(null); setNote(null);
    try {
      const r = await work();
      if (!r.ok) setError(r.error ?? 'That did not go through.');
      else { if (r.note) setNote(r.note); clear?.(); router.refresh(); void refresh(); }
      return r;
    } catch {
      setError('Could not reach the Anaya services.');
      return { ok: false } as PricingExtrasResult<T>;
    } finally { setBusy(false); }
  }
  const skuLabel = (id: string) => {
    const s = skus.find((x) => x.id === id);
    return s ? `${s.skuCode} · ${s.name}` : id;
  };

  return (
    <div>
      <h2 className="mb-2 mt-8 text-xl font-semibold text-ink-strong">Promotions, discount rules &amp; price approvals</h2>
      {error ? <p role="alert" className="mb-3 rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">{error}</p> : null}
      {note ? <p role="status" className="mb-3 rounded-lg border border-emerald-900 bg-emerald-950/60 px-4 py-3 text-sm text-emerald-200">{note}</p> : null}

      <section className={sec} aria-label="Promotions">
        <h3 className={head}>Promotions</h3>
        <ul className="mb-3 divide-y divide-slate-800 text-sm">
          {promotions.map((p) => (
            <li key={p.id} className="py-2">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span><strong className="text-white">{p.name}</strong>
                  <span className="ml-2 text-slate-400">{p.code} · {p.promotionType ?? '—'} · {p.status}
                    {p.startsAt ? ` · ${new Date(p.startsAt).toLocaleDateString('en-IN')}` : ''}
                    {p.endsAt ? ` → ${new Date(p.endsAt).toLocaleDateString('en-IN')}` : ''}</span></span>
                <span className="flex flex-wrap gap-2">
                  <button type="button" className={btn} onClick={async () => {
                    const r = await loadPromotionSkusAction(p.id);
                    if (r.ok && r.data) setPromoSkus({ ...promoSkus, [p.id]: r.data });
                    else setError(r.error ?? 'Could not load promotion products.');
                  }}>Products</button>
                  {canWrite && p.status !== 'ACTIVE' ? (
                    <button type="button" className={btn} disabled={busy}
                      onClick={() => run(() => promotionVerbAction(p.id, 'activate'))}>Activate</button>) : null}
                  {canWrite && p.status === 'ACTIVE' ? (
                    <button type="button" className={btn} disabled={busy}
                      onClick={() => run(() => promotionVerbAction(p.id, 'end'))}>End</button>) : null}
                  {canWrite && p.status !== 'CANCELLED' && p.status !== 'ENDED' ? (
                    <button type="button" className={btn} disabled={busy}
                      onClick={() => { if (window.confirm(`Cancel promotion ${p.name}?`)) void run(() => promotionVerbAction(p.id, 'cancel')); }}>Cancel</button>) : null}
                </span>
              </div>
              {promoSkus[p.id] ? (
                <ul className="mt-1 text-slate-400">
                  {promoSkus[p.id].length === 0 ? <li>No products attached yet.</li>
                    : promoSkus[p.id].map((s) => (
                      <li key={s.id}>{skuLabel(s.skuId)} — {s.discountType} {s.value}</li>))}
                </ul>
              ) : null}
            </li>))}
        </ul>
        {promotions.length === 0 ? <p className="mb-3 text-sm text-slate-400">No promotions yet.</p> : null}
        {canWrite ? (<>
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-4">
            <F label="Code"><input className={input} value={promo.code} onChange={(e) => setPromo({ ...promo, code: e.target.value })} /></F>
            <F label="Name"><input className={input} value={promo.name} onChange={(e) => setPromo({ ...promo, name: e.target.value })} /></F>
            <F label="Type"><input className={input} value={promo.promotionType} placeholder="PERCENT_OFF / BOGO / THRESHOLD"
              onChange={(e) => setPromo({ ...promo, promotionType: e.target.value })} /></F>
            <F label="% off"><input type="number" min={0} step="any" className={input} value={promo.percentOff}
              onChange={(e) => setPromo({ ...promo, percentOff: e.target.value })} /></F>
            <F label="Threshold ₹"><input type="number" min={0} step="any" className={input} value={promo.thresholdAmount}
              onChange={(e) => setPromo({ ...promo, thresholdAmount: e.target.value })} /></F>
            <F label="Amount off ₹"><input type="number" min={0} step="any" className={input} value={promo.amountOff}
              onChange={(e) => setPromo({ ...promo, amountOff: e.target.value })} /></F>
            <F label="Buy qty"><input type="number" min={0} step="any" className={input} value={promo.buyQty}
              onChange={(e) => setPromo({ ...promo, buyQty: e.target.value })} /></F>
            <F label="Get qty"><input type="number" min={0} step="any" className={input} value={promo.getQty}
              onChange={(e) => setPromo({ ...promo, getQty: e.target.value })} /></F>
            <F label="Starts"><input type="datetime-local" className={input} value={promo.startsAt}
              onChange={(e) => setPromo({ ...promo, startsAt: e.target.value })} /></F>
            <F label="Ends"><input type="datetime-local" className={input} value={promo.endsAt}
              onChange={(e) => setPromo({ ...promo, endsAt: e.target.value })} /></F>
            <label className="flex min-h-[44px] items-center gap-2 text-sm text-slate-300">
              <input type="checkbox" checked={promo.stackable}
                onChange={(e) => setPromo({ ...promo, stackable: e.target.checked })} /> Stackable
            </label>
          </div>
          <button type="button" className={`${btn} mt-2`} disabled={busy}
            onClick={() => run(() => createPromotionAction(promo), clearPromo)}>Create promotion</button>
          <div className="mt-4 grid grid-cols-1 gap-2 sm:grid-cols-4">
            <F label="Promotion"><select className={input} value={promoSku.promotionId}
              onChange={(e) => setPromoSku({ ...promoSku, promotionId: e.target.value })}>
              <option value="">Choose promotion</option>
              {promotions.map((p) => <option key={p.id} value={p.id}>{p.name} ({p.status})</option>)}
            </select></F>
            <F label="Product"><select className={input} value={promoSku.skuId}
              onChange={(e) => setPromoSku({ ...promoSku, skuId: e.target.value })}>
              <option value="">Choose product</option>
              {skus.map((s) => <option key={s.id} value={s.id}>{s.skuCode} · {s.name}</option>)}
            </select></F>
            <F label="Discount type"><select className={input} value={promoSku.discountType}
              onChange={(e) => setPromoSku({ ...promoSku, discountType: e.target.value })}>
              <option value="PERCENT">PERCENT</option><option value="AMOUNT">AMOUNT</option></select></F>
            <F label="Value"><input type="number" min={0} step="any" className={input} value={promoSku.value}
              onChange={(e) => setPromoSku({ ...promoSku, value: e.target.value })} /></F>
          </div>
          <button type="button" className={`${btn} mt-2`} disabled={busy}
            onClick={() => run(() => addPromotionSkuAction(promoSku), clearPromoSku)}>Add product to promotion</button>
        </>) : <p className="text-sm text-muted">Read-only — needs pricing.write.</p>}
      </section>

      <section className={sec} aria-label="Discount rules">
        <h3 className={head}>Discount rules</h3>
        <ul className="mb-3 divide-y divide-slate-800 text-sm">
          {rules.map((r) => (
            <li key={r.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
              <span><strong className="text-white">{r.name}</strong>
                <span className="ml-2 text-slate-400">{r.code} · {r.discountType} {r.value}
                  {r.maxDiscountAmount !== null ? ` · max ₹${r.maxDiscountAmount}` : ''} · {r.status}</span></span>
              {canWrite && r.status !== 'ACTIVE' ? (
                <button type="button" className={btn} disabled={busy}
                  onClick={() => run(() => activateDiscountRuleAction(r.id))}>Activate</button>) : null}
            </li>))}
        </ul>
        {rules.length === 0 ? <p className="mb-3 text-sm text-slate-400">No discount rules yet.</p> : null}
        {canWrite ? (<>
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-4">
            <F label="Code"><input className={input} value={rule.code} onChange={(e) => setRule({ ...rule, code: e.target.value })} /></F>
            <F label="Name"><input className={input} value={rule.name} onChange={(e) => setRule({ ...rule, name: e.target.value })} /></F>
            <F label="Type"><select className={input} value={rule.discountType}
              onChange={(e) => setRule({ ...rule, discountType: e.target.value })}>
              <option value="PERCENT">PERCENT</option><option value="AMOUNT">AMOUNT</option></select></F>
            <F label="Value"><input type="number" min={0} step="any" className={input} value={rule.value}
              onChange={(e) => setRule({ ...rule, value: e.target.value })} /></F>
            <F label="Max discount ₹"><input type="number" min={0} step="any" className={input} value={rule.maxDiscountAmount}
              onChange={(e) => setRule({ ...rule, maxDiscountAmount: e.target.value })} /></F>
            <F label="Valid from"><input type="date" className={input} value={rule.validFrom}
              onChange={(e) => setRule({ ...rule, validFrom: e.target.value })} /></F>
            <F label="Valid to"><input type="date" className={input} value={rule.validTo}
              onChange={(e) => setRule({ ...rule, validTo: e.target.value })} /></F>
          </div>
          <button type="button" className={`${btn} mt-2`} disabled={busy}
            onClick={() => run(() => createDiscountRuleAction(rule), clearRule)}>Create discount rule</button>
        </>) : null}
      </section>

      <section className={sec} aria-label="Price change approvals">
        <h3 className={head}>Price-change approvals</h3>
        <p className="mb-3 text-sm text-muted">
          Request → approve/reject → apply to a price list. Direct price set
          above stays available; this flow is for margin-sensitive changes.
        </p>
        <ul className="mb-3 divide-y divide-slate-800 text-sm">
          {pending.map((c) => (
            <li key={c.id} className="py-2">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <span><strong className="text-white">{skuLabel(c.skuId)}</strong>
                  <span className="ml-2 text-slate-400">
                    {c.oldPrice === null ? '—' : `₹${c.oldPrice}`} → ₹{c.newPrice} · {c.status}
                    {c.reason ? ` · ${c.reason}` : ''}
                    {c.marginCheckPassed ? ' · margin checked' : ''}
                  </span></span>
                {canWrite ? (
                  <span className="flex flex-wrap items-center gap-2">
                    <button type="button" className={btn} disabled={busy}
                      onClick={() => run(() => approvePriceChangeAction(c.id, true))}>Approve</button>
                    <button type="button" className={btn} disabled={busy}
                      onClick={() => run(() => rejectPriceChangeAction(c.id))}>Reject</button>
                    <label className="text-xs text-slate-400">
                      <span className="sr-only">Apply to price list</span>
                      <select className={input} value={applyList[c.id] ?? ''}
                        onChange={(e) => setApplyList({ ...applyList, [c.id]: e.target.value })}>
                        <option value="">Apply to list…</option>
                        {priceLists.filter((l) => l.status !== 'ARCHIVED')
                          .map((l) => <option key={l.id} value={l.id}>{l.name} ({l.status})</option>)}
                      </select>
                    </label>
                    <button type="button" className={btn} disabled={busy || !applyList[c.id]}
                      onClick={() => run(() => applyPriceChangeAction(c.id, applyList[c.id] ?? ''))}>Apply</button>
                  </span>
                ) : null}
              </div>
            </li>))}
        </ul>
        {pending.length === 0 ? <p className="mb-3 text-sm text-slate-400">No pending price changes.</p> : null}
        {canWrite ? (<>
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-4">
            <F label="Product"><select className={input} value={change.skuId}
              onChange={(e) => setChange({ ...change, skuId: e.target.value })}>
              <option value="">Choose product</option>
              {skus.map((s) => <option key={s.id} value={s.id}>{s.skuCode} · {s.name}</option>)}
            </select></F>
            <F label="New price ₹"><input type="number" min={0} step="any" className={input} value={change.newPrice}
              onChange={(e) => setChange({ ...change, newPrice: e.target.value })} /></F>
            <F label="Reason"><input className={input} value={change.reason}
              onChange={(e) => setChange({ ...change, reason: e.target.value })} /></F>
            <label className="flex min-h-[44px] items-center gap-2 text-sm text-slate-300">
              <input type="checkbox" checked={change.marginCheckPassed}
                onChange={(e) => setChange({ ...change, marginCheckPassed: e.target.checked })} />
              Margin check passed
            </label>
          </div>
          <button type="button" className={`${btn} mt-2`} disabled={busy}
            onClick={() => run(() => requestPriceChangeAction(change), clearChange)}>Request price change</button>
        </>) : null}
      </section>

      <section className={sec} aria-label="Effective price and history">
        <h3 className={head}>Effective price &amp; history</h3>
        <div className="grid grid-cols-1 gap-2 sm:grid-cols-3">
          <F label="Product"><select className={input} value={lookup.skuId}
            onChange={(e) => setLookup({ ...lookup, skuId: e.target.value })}>
            <option value="">Choose product</option>
            {skus.map((s) => <option key={s.id} value={s.id}>{s.skuCode} · {s.name}</option>)}
          </select></F>
          <F label="Store (optional)"><select className={input} value={lookup.storeId}
            onChange={(e) => setLookup({ ...lookup, storeId: e.target.value })}>
            <option value="">Any / central</option>
            {stores.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
          </select></F>
          <button type="button" className={`${btn} self-end`} disabled={busy || !lookup.skuId}
            onClick={async () => {
              const r = await run(() => effectivePriceAction(lookup.skuId, lookup.storeId));
              if (r.ok && r.data) { setEffective(r.data.effective); setHistory(r.data.history); }
            }}>Look up</button>
        </div>
        {effective ? (
          <p className="mt-3 text-sm text-slate-300" role="status">
            {skuLabel(effective.skuId)}: MRP {effective.mrp === null ? '—' : `₹${effective.mrp}`} ·
            selling ₹{effective.sellingPrice} · discount ₹{effective.discountAmount} ·
            <strong className="text-white"> final ₹{effective.finalPrice}</strong>
            {effective.priceListCode ? ` · list ${effective.priceListCode}` : ''}
            {effective.appliedPromotionCode ? ` · promotion ${effective.appliedPromotionCode}` : ''}
            {' '}· as of {effective.asOf}
          </p>
        ) : null}
        {history.length > 0 ? (
          <ul className="mt-2 divide-y divide-slate-800 text-sm text-slate-400">
            {history.map((h) => (
              <li key={h.id} className="py-1.5">
                {new Date(h.createdAt).toLocaleString('en-IN')} ·{' '}
                {h.oldPrice === null ? '—' : `₹${h.oldPrice}`} → {h.newPrice === null ? '—' : `₹${h.newPrice}`}
                {h.reason ? ` · ${h.reason}` : ''}
              </li>))}
          </ul>
        ) : effective ? <p className="mt-2 text-sm text-slate-400">No price history recorded for this product.</p> : null}
      </section>
    </div>
  );
}
