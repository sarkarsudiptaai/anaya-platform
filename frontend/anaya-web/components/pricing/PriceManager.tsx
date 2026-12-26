// Prices manager (Catalog → Prices, 2026-12-26 gap fix): create +
// activate a price list, set MRP/selling price per product. The till
// charges the effective price from the active list. Live only.
'use client';

import { useState } from 'react';
import { useRouter } from 'next/navigation';

import Dashlet from '@/components/ui/Dashlet';
import StatusPill from '@/components/ui/StatusPill';
import type { Sku } from '@/lib/api';
import type { PriceList, PriceListItem } from '@/lib/pricing-api';
import {
  activatePriceListAction,
  createPriceListAction,
  setPriceAction,
} from './actions';
import { archivePriceListAction } from './extras-actions';
import { useFormDraft } from '@/lib/draft';

export type PriceManagerProps = {
  canWrite: boolean;
  priceLists: PriceList[];
  /** Items of the selected list (not just first/active — Slice B). */
  items: PriceListItem[];
  itemsTotal?: number;
  selectedListId?: string;
  skus: Sku[];
  stores: { id: string; name: string }[];
  today: string;
};

const inputCls =
  'w-full rounded-md border border-panel-border bg-[#0b1220] px-3 py-2 text-sm text-white';
const labelCls = 'mb-1 block text-slate-400';

export default function PriceManager({
  canWrite,
  priceLists,
  items,
  itemsTotal,
  selectedListId,
  skus,
  stores,
  today,
}: PriceManagerProps) {
  const router = useRouter();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [list, setList, clearListDraft] = useFormDraft('pricing-new-list', {
    code: '', name: '', scope: 'STORE', storeId: stores[0]?.id ?? '',
  });
  const activeLists = priceLists.filter((l) => l.status === 'ACTIVE');
  const [price, setPriceForm, clearPriceDraft] = useFormDraft('pricing-set-price', {
    priceListId: selectedListId ?? activeLists[0]?.id ?? priceLists[0]?.id ?? '',
    skuId: skus[0]?.id ?? '',
    mrp: '',
    sellingPrice: '',
  });
  const selectedList = priceLists.find((l) => l.id === (selectedListId ?? price.priceListId));

  async function run(work: () => Promise<string | null>) {
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      const message = await work();
      if (message) setNotice(message);
      router.refresh();
    } catch {
      setError('Could not reach the Anaya services.');
    } finally {
      setBusy(false);
    }
  }

  const skuName = (id: string) =>
    skus.find((s) => s.id === id)?.name ?? id;

  return (
    <div className="space-y-4">
      {error !== null && (
        <div role="alert" className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">{error}</div>
      )}
      {notice !== null && (
        <div role="status" className="rounded-lg border border-emerald-900 bg-emerald-950/60 px-4 py-3 text-sm text-emerald-200">{notice}</div>
      )}
      {!canWrite ? (
        <p className="text-sm text-amber-200">
          Viewing only — setting prices needs the pricing.write permission.
        </p>
      ) : null}

      <Dashlet title="Price lists" pill={{ label: `${priceLists.length} lists`, tone: 'neutral' }}>
        {priceLists.length === 0 ? (
          <p className="mb-3 text-sm text-slate-400">No price lists yet — create one; it is activated immediately.</p>
        ) : (
          <ul className="mb-3 divide-y divide-slate-800 text-sm">
            {priceLists.map((l) => (
              <li key={l.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <span>
                  <span className="font-semibold text-white">{l.name}</span>
                  <span className="ml-2 text-slate-400">{l.code} · {l.scope}{l.storeId ? ` · ${stores.find((s) => s.id === l.storeId)?.name ?? 'store'}` : ''} · {l.currency}</span>
                </span>
                <span className="flex items-center gap-2">
                  <StatusPill tone={l.status === 'ACTIVE' ? 'green' : 'amber'}>{l.status}</StatusPill>
                  {canWrite && l.status !== 'ACTIVE' ? (
                    <button type="button" disabled={busy}
                      onClick={() => run(async () => {
                        const r = await activatePriceListAction(l.id);
                        if (!r.ok) { setError(r.error ?? 'Activate failed.'); return null; }
                        return `${l.name} is now ACTIVE.`;
                      })}
                      className="rounded-md border border-accent px-3 py-1 text-xs font-medium text-accent-soft disabled:opacity-50">
                      Activate
                    </button>
                  ) : null}
                  {canWrite && l.status !== 'ARCHIVED' ? (
                    <button type="button" disabled={busy}
                      onClick={() => {
                        if (!window.confirm(`Archive price list ${l.name}? It stops being used for new prices.`)) return;
                        void run(async () => {
                          const r = await archivePriceListAction(l.id);
                          if (!r.ok) { setError(r.error ?? 'Archive failed.'); return null; }
                          return `${l.name} archived.`;
                        });
                      }}
                      className="rounded-md border border-panel-border px-3 py-1 text-xs font-medium text-slate-300 disabled:opacity-50">
                      Archive
                    </button>
                  ) : null}
                  <a href={`/app/catalog/prices?listId=${l.id}`}
                    className="rounded-md border border-panel-border px-3 py-1 text-xs font-medium text-teal-300 no-underline">
                    View items
                  </a>
                </span>
              </li>
            ))}
          </ul>
        )}
        {canWrite ? (
          <>
            <div className="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-4">
              <label className="block text-sm"><span className={labelCls}>Code *</span>
                <input value={list.code} onChange={(e) => setList({ ...list, code: e.target.value })} className={inputCls} /></label>
              <label className="block text-sm"><span className={labelCls}>Name *</span>
                <input value={list.name} onChange={(e) => setList({ ...list, name: e.target.value })} className={inputCls} /></label>
              <label className="block text-sm"><span className={labelCls}>Scope *</span>
                <select value={list.scope} onChange={(e) => setList({ ...list, scope: e.target.value })} className={inputCls}>
                  <option value="STORE">STORE — one store</option>
                  <option value="CENTRAL">CENTRAL — all stores</option>
                </select></label>
              <label className="block text-sm"><span className={labelCls}>Store</span>
                <select value={list.storeId} disabled={list.scope !== 'STORE'}
                  onChange={(e) => setList({ ...list, storeId: e.target.value })} className={inputCls}>
                  {stores.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
                </select></label>
            </div>
            <button type="button" disabled={busy}
              onClick={() => run(async () => {
                const r = await createPriceListAction(list);
                if (!r.ok) { setError(r.error ?? 'Price list not created.'); return null; }
                if (r.priceList) { setPriceForm((p) => ({ ...p, priceListId: r.priceList!.id })); clearListDraft(); }
                return `Price list ${r.priceList?.name ?? ''} created and ACTIVE.`;
              })}
              className="mt-3 rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50">
              {busy ? 'Saving…' : 'Create + activate price list'}
            </button>
          </>
        ) : null}
      </Dashlet>

      <Dashlet title={`Set a price${selectedList ? ` — ${selectedList.name}` : ''}`}
        pill={{ label: `${itemsTotal ?? items.length} priced in selected list`, tone: 'neutral' }}>
        {skus.length === 0 ? (
          <p className="text-sm text-amber-200">No products yet — create a product in Catalog first.</p>
        ) : canWrite ? (
          <>
            <div className="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-4">
              <label className="block text-sm"><span className={labelCls}>Price list *</span>
                <select value={price.priceListId} onChange={(e) => {
                    setPriceForm({ ...price, priceListId: e.target.value });
                    router.push(`/app/catalog/prices?listId=${e.target.value}`);
                  }} className={inputCls}>
                  <option value="">Choose price list</option>
                  {priceLists.map((l) => <option key={l.id} value={l.id}>{l.name} ({l.status})</option>)}
                </select></label>
              <label className="block text-sm"><span className={labelCls}>Product *</span>
                <select value={price.skuId} onChange={(e) => setPriceForm({ ...price, skuId: e.target.value })} className={inputCls}>
                  <option value="">Choose product</option>
                  {skus.map((s) => <option key={s.id} value={s.id}>{s.name} ({s.skuCode})</option>)}
                </select></label>
              <label className="block text-sm"><span className={labelCls}>MRP ₹</span>
                <input type="number" min={0} step="any" value={price.mrp} placeholder="66"
                  onChange={(e) => setPriceForm({ ...price, mrp: e.target.value })} className={inputCls} /></label>
              <label className="block text-sm"><span className={labelCls}>Selling price ₹ *</span>
                <input type="number" min={0} step="any" value={price.sellingPrice} placeholder="66"
                  onChange={(e) => setPriceForm({ ...price, sellingPrice: e.target.value })} className={inputCls} /></label>
            </div>
            <button type="button" disabled={busy}
              onClick={() => run(async () => {
                const r = await setPriceAction({ ...price, validFrom: today });
                if (!r.ok) { setError(r.error ?? 'Price not set.'); return null; }
                clearPriceDraft();
                return `Price set: ${skuName(price.skuId)} ₹${price.sellingPrice} from ${today}. The till will charge this.`;
              })}
              className="mt-3 rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50">
              {busy ? 'Saving…' : 'Set price'}
            </button>
          </>
        ) : null}
        {items.length > 0 ? (
          <ul className="mt-4 divide-y divide-slate-800 text-sm">
            {items.map((item) => (
              <li key={item.id} className="flex flex-wrap justify-between gap-2 py-2">
                <span className="font-medium text-white">{skuName(item.skuId)}</span>
                <span className="text-slate-400">
                  MRP {item.mrp === null ? '—' : `₹${item.mrp}`} · Selling ₹{item.sellingPrice ?? '—'} · from {item.validFrom}
                </span>
              </li>
            ))}
          </ul>
        ) : (
          <p className="mt-3 text-sm text-slate-400">No prices set yet in the selected price list.</p>
        )}
      </Dashlet>
    </div>
  );
}
