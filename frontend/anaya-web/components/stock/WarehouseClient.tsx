// Minimal warehouse screen: warehouses, locations, transfers
// (create+line → dispatch → receive full qty), picks list (read).
// Live only, honest errors; writes gated by warehouse.write in UI and API.
'use client';
import { useState } from 'react';
import { useRouter } from 'next/navigation';
import Dashlet from '@/components/ui/Dashlet';
import StatusPill from '@/components/ui/StatusPill';
import type { Pick, StockTransfer, StorageLocation, Warehouse } from '@/lib/warehouse-api';
import {
  cancelTransferAction, createLocationAction, createTransferAction,
  createWarehouseAction, dispatchTransferAction, receiveTransferAction,
} from './ops-actions';

const inputCls = 'w-full rounded-md border border-panel-border bg-[#0b1220] px-3 py-2 text-sm text-white';
const labelCls = 'mb-1 block text-slate-400';
const btn = 'rounded-md border border-accent px-3 py-1 text-xs font-medium text-accent-soft disabled:opacity-50';

export default function WarehouseClient({
  canWrite, warehouses, locations, transfers, picks, stores, skus, defaultTransferNumber, loadErrors,
}: {
  canWrite: boolean;
  warehouses: Warehouse[]; locations: StorageLocation[];
  transfers: StockTransfer[]; picks: Pick[];
  stores: { id: string; name: string }[];
  skus: { id: string; name: string; skuCode: string }[];
  defaultTransferNumber: string;
  loadErrors: string[];
}) {
  const router = useRouter();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [wh, setWh] = useState({ code: '', name: '', storeId: stores[0]?.id ?? '', address: '' });
  const [loc, setLoc] = useState({ warehouseId: warehouses[0]?.id ?? '', code: '', zone: '', capacity: '' });
  const [tr, setTr] = useState({
    transferNumber: defaultTransferNumber,
    fromStoreId: stores[0]?.id ?? '', toStoreId: stores[1]?.id ?? stores[0]?.id ?? '',
    skuId: skus[0]?.id ?? '', qty: '',
  });
  const storeName = (id: string) => stores.find((s) => s.id === id)?.name ?? id.slice(0, 8);
  const whName = (id: string) => warehouses.find((w) => w.id === id)?.name ?? id.slice(0, 8);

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
      {loadErrors.map((e) => (
        <div key={e} role="alert" className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">{e}</div>
      ))}
      {error && <div role="alert" className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">{error}</div>}
      {notice && <div role="status" className="rounded-lg border border-emerald-900 bg-emerald-950/60 px-4 py-3 text-sm text-emerald-200">{notice}</div>}
      {!canWrite && (
        <p className="rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200">
          Read-only: creating warehouses, locations and transfers needs the warehouse.write permission.
        </p>
      )}

      <Dashlet title="Warehouses" pill={{ label: `${warehouses.length}`, tone: 'neutral' }}>
        {warehouses.length === 0 ? <p className="text-sm text-slate-400">No warehouses yet.</p> : (
          <ul className="divide-y divide-slate-800 text-sm">
            {warehouses.map((w) => (
              <li key={w.id} className="py-2">
                <span className="font-semibold text-white">{w.name}</span>
                <span className="ml-2 text-slate-400">{w.code}{w.storeId ? ` · serves ${storeName(w.storeId)}` : ''}{w.address ? ` · ${w.address}` : ''}</span>
              </li>
            ))}
          </ul>
        )}
        {canWrite && (
          <div className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-4">
            <label className="block text-sm"><span className={labelCls}>Code *</span>
              <input value={wh.code} placeholder="WH-001" onChange={(e) => setWh({ ...wh, code: e.target.value })} className={inputCls} /></label>
            <label className="block text-sm"><span className={labelCls}>Name *</span>
              <input value={wh.name} onChange={(e) => setWh({ ...wh, name: e.target.value })} className={inputCls} /></label>
            <label className="block text-sm"><span className={labelCls}>Serves store</span>
              <select value={wh.storeId} onChange={(e) => setWh({ ...wh, storeId: e.target.value })} className={inputCls}>
                <option value="">None</option>
                {stores.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
              </select></label>
            <label className="block text-sm"><span className={labelCls}>Address</span>
              <input value={wh.address} onChange={(e) => setWh({ ...wh, address: e.target.value })} className={inputCls} /></label>
            <button type="button" disabled={busy} className="rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
              onClick={() => run(() => createWarehouseAction(wh))}>
              {busy ? 'Saving…' : 'Create warehouse'}
            </button>
          </div>
        )}
      </Dashlet>

      <Dashlet title="Storage locations" pill={{ label: `${locations.length}`, tone: 'neutral' }}>
        {locations.length === 0 ? <p className="text-sm text-slate-400">No locations yet.</p> : (
          <ul className="divide-y divide-slate-800 text-sm">
            {locations.map((l) => (
              <li key={l.id} className="py-2">
                <span className="font-semibold text-white">{l.code}</span>
                <span className="ml-2 text-slate-400">{whName(l.warehouseId)}{l.zone ? ` · zone ${l.zone}` : ''}{l.capacity != null ? ` · capacity ${l.capacity}` : ''}</span>
              </li>
            ))}
          </ul>
        )}
        {canWrite && (
          <div className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-4">
            <label className="block text-sm"><span className={labelCls}>Warehouse *</span>
              <select value={loc.warehouseId} onChange={(e) => setLoc({ ...loc, warehouseId: e.target.value })} className={inputCls}>
                <option value="">Choose warehouse</option>
                {warehouses.map((w) => <option key={w.id} value={w.id}>{w.name} ({w.code})</option>)}
              </select></label>
            <label className="block text-sm"><span className={labelCls}>Code *</span>
              <input value={loc.code} placeholder="A-01-01" onChange={(e) => setLoc({ ...loc, code: e.target.value })} className={inputCls} /></label>
            <label className="block text-sm"><span className={labelCls}>Zone</span>
              <input value={loc.zone} onChange={(e) => setLoc({ ...loc, zone: e.target.value })} className={inputCls} /></label>
            <label className="block text-sm"><span className={labelCls}>Capacity</span>
              <input type="number" min={0} step="any" value={loc.capacity} onChange={(e) => setLoc({ ...loc, capacity: e.target.value })} className={inputCls} /></label>
            <button type="button" disabled={busy || warehouses.length === 0} className="rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
              onClick={() => run(() => createLocationAction(loc))}>
              {busy ? 'Saving…' : 'Create location'}
            </button>
          </div>
        )}
      </Dashlet>

      <Dashlet title="Stock transfers" pill={{ label: `${transfers.length}`, tone: 'neutral' }}>
        {transfers.length === 0 ? <p className="text-sm text-slate-400">No transfers yet.</p> : (
          <ul className="divide-y divide-slate-800 text-sm">
            {transfers.map((t) => (
              <li key={t.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <span>
                  <span className="font-semibold text-white">{t.transferNumber}</span>
                  <span className="ml-2 text-slate-400">{storeName(t.fromStoreId)} → {storeName(t.toStoreId)}</span>
                  <span className="ml-2"><StatusPill tone={t.status === 'RECEIVED' ? 'green' : t.status === 'CANCELLED' ? 'red' : 'amber'}>{t.status}</StatusPill></span>
                </span>
                {canWrite && (
                  <span className="flex gap-2">
                    {t.status === 'DRAFT' && <>
                      <button type="button" disabled={busy} className={btn}
                        onClick={() => { if (window.confirm(`Dispatch ${t.transferNumber}? Stock leaves ${storeName(t.fromStoreId)} and is in transit until received.`)) void run(() => dispatchTransferAction(t.id)); }}>
                        Dispatch</button>
                      <button type="button" disabled={busy} className="rounded-md border border-red-900 px-3 py-1 text-xs text-red-300 disabled:opacity-50"
                        onClick={() => { if (window.confirm(`Cancel ${t.transferNumber}?`)) void run(() => cancelTransferAction(t.id)); }}>
                        Cancel</button>
                    </>}
                    {t.status === 'IN_TRANSIT' && (
                      <button type="button" disabled={busy} className={btn}
                        onClick={() => { if (window.confirm(`Receive ${t.transferNumber} in full at ${storeName(t.toStoreId)}?`)) void run(() => receiveTransferAction(t.id)); }}>
                        Receive in full</button>
                    )}
                  </span>
                )}
              </li>
            ))}
          </ul>
        )}
        {canWrite && (
          <>
            <div className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-3 lg:grid-cols-5">
              <label className="block text-sm"><span className={labelCls}>Transfer number *</span>
                <input value={tr.transferNumber} onChange={(e) => setTr({ ...tr, transferNumber: e.target.value })} className={inputCls} /></label>
              <label className="block text-sm"><span className={labelCls}>From store *</span>
                <select value={tr.fromStoreId} onChange={(e) => setTr({ ...tr, fromStoreId: e.target.value })} className={inputCls}>
                  {stores.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
                </select></label>
              <label className="block text-sm"><span className={labelCls}>To store *</span>
                <select value={tr.toStoreId} onChange={(e) => setTr({ ...tr, toStoreId: e.target.value })} className={inputCls}>
                  {stores.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
                </select></label>
              <label className="block text-sm"><span className={labelCls}>Product *</span>
                <select value={tr.skuId} onChange={(e) => setTr({ ...tr, skuId: e.target.value })} className={inputCls}>
                  <option value="">Choose product</option>
                  {skus.map((s) => <option key={s.id} value={s.id}>{s.name} ({s.skuCode})</option>)}
                </select></label>
              <label className="block text-sm"><span className={labelCls}>Qty *</span>
                <input type="number" min={0} step="any" value={tr.qty} onChange={(e) => setTr({ ...tr, qty: e.target.value })} className={inputCls} /></label>
            </div>
            <button type="button" disabled={busy}
              onClick={() => run(() => createTransferAction({ ...tr, qty: Number(tr.qty) }))}
              className="mt-3 rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50">
              {busy ? 'Saving…' : 'Create transfer (DRAFT)'}
            </button>
            <p className="mt-2 text-sm text-slate-400">
              One line per transfer on this minimal screen. Dispatch moves stock out of the source;
              receiving in full moves it into the destination. Short receipt is not offered here.
            </p>
          </>
        )}
      </Dashlet>

      <Dashlet title="Picks" pill={{ label: `${picks.length}`, tone: 'neutral' }}>
        {picks.length === 0 ? <p className="text-sm text-slate-400">No picks yet — picks are generated from orders.</p> : (
          <ul className="divide-y divide-slate-800 text-sm">
            {picks.map((p) => (
              <li key={p.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <span><span className="font-semibold text-white">Pick {p.id.slice(0, 8)}</span>
                  <span className="ml-2 text-slate-400">{whName(p.warehouseId)} · order {p.orderId.slice(0, 8)}</span></span>
                <StatusPill tone={p.status === 'COMPLETED' ? 'green' : 'amber'}>{p.status}</StatusPill>
              </li>
            ))}
          </ul>
        )}
      </Dashlet>
    </div>
  );
}
