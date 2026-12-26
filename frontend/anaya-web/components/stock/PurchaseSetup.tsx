// Supplier + purchase-order setup on Receive stock (2026-12-26 gap fix):
// create supplier, create PO (lines SKU/qty/unit cost), approve + submit —
// then the PO appears in Open purchase orders below for GRN receiving.
// Live only: write actions show honest API errors, never demo fallback.
'use client';

import { useState } from 'react';
import { useRouter } from 'next/navigation';

import Dashlet from '@/components/ui/Dashlet';
import StatusPill from '@/components/ui/StatusPill';
import type { Sku } from '@/lib/api';
import type { PurchaseOrder, Supplier } from '@/lib/procurement-api';
import {
  approveSubmitPoAction, cancelPoAction,
  createPurchaseOrderAction,
  createSupplierAction,
  deactivateSupplierAction,
  updateSupplierAction,
} from './actions';

export type PurchaseSetupProps = {
  canWrite: boolean;
  suppliers: Supplier[];
  draftPOs: PurchaseOrder[];
  skus: Sku[];
  stores: { id: string; name: string }[];
  defaultPoNumber: string;
  orderDate: string;
};

type LineForm = { skuId: string; qty: string; unitCost: string };

const inputCls =
  'w-full rounded-md border border-panel-border bg-[#0b1220] px-3 py-2 text-sm text-white';
const labelCls = 'mb-1 block text-slate-400';

export default function PurchaseSetup({
  canWrite,
  suppliers,
  draftPOs,
  skus,
  stores,
  defaultPoNumber,
  orderDate,
}: PurchaseSetupProps) {
  const router = useRouter();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [supplier, setSupplier] = useState({ code: '', name: '', gstin: '', paymentTerms: '' });
  const [editing, setEditing] = useState<Supplier | null>(null);
  const activeSuppliers = suppliers.filter((x) => x.status === 'ACTIVE');
  const [po, setPo] = useState({
    poNumber: defaultPoNumber,
    supplierId: suppliers.find((x) => x.status === 'ACTIVE')?.id ?? '',
    storeId: stores[0]?.id ?? '',
    expectedDate: '',
  });
  const [lines, setLines] = useState<LineForm[]>([
    { skuId: skus[0]?.id ?? '', qty: '50', unitCost: '' },
  ]);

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

  if (!canWrite) {
    return (
      <Dashlet title="Suppliers & purchase orders">
        <p className="text-sm text-slate-400">
          You can receive against open orders below. Creating suppliers and
          purchase orders needs the procurement.write permission.
        </p>
      </Dashlet>
    );
  }

  return (
    <div className="space-y-4">
      {error !== null && (
        <div role="alert" className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
          {error}
        </div>
      )}
      {notice !== null && (
        <div role="status" className="rounded-lg border border-emerald-900 bg-emerald-950/60 px-4 py-3 text-sm text-emerald-200">
          {notice}
        </div>
      )}

      <Dashlet title="1 · Supplier" pill={{ label: `${suppliers.length} suppliers`, tone: 'neutral' }}>
        {suppliers.length > 0 ? (
          <ul className="mb-3 divide-y divide-slate-800 text-sm">
            {suppliers.map((s) => (
              <li key={s.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <span>
                  <span className="font-semibold text-white">{s.name}</span>
                  <span className="ml-2 text-slate-400">{s.code}{s.gstin ? ` · ${s.gstin}` : ''}{s.paymentTerms ? ` · ${s.paymentTerms}` : ''}</span>
                  <span className="ml-2"><StatusPill tone={s.status === 'ACTIVE' ? 'green' : 'neutral'}>{s.status}</StatusPill></span>
                </span>
                <span className="flex gap-2">
                  <button type="button" disabled={busy}
                    onClick={() => { setEditing(s); setSupplier({ code: s.code, name: s.name, gstin: s.gstin ?? '', paymentTerms: s.paymentTerms ?? '' }); }}
                    className="rounded-md border border-accent px-3 py-1 text-xs font-medium text-accent-soft disabled:opacity-50">
                    Edit
                  </button>
                  {s.status === 'ACTIVE' ? (
                    <button type="button" disabled={busy}
                      onClick={() => {
                        if (!window.confirm(`Deactivate ${s.name}? It will no longer appear for new purchase orders. Existing orders are unchanged.`)) return;
                        run(async () => {
                          const r = await deactivateSupplierAction(s.id);
                          if (!r.ok) { setError(r.error ?? 'Deactivate failed.'); return null; }
                          return `${s.name} deactivated.`;
                        });
                      }}
                      className="rounded-md border border-red-900 px-3 py-1 text-xs text-red-300 hover:bg-red-950 disabled:opacity-50">
                      Deactivate
                    </button>
                  ) : null}
                </span>
              </li>
            ))}
          </ul>
        ) : (
          <p className="mb-3 text-sm text-slate-400">No suppliers yet — create the first one.</p>
        )}
        {editing ? (
          <p className="mb-2 text-sm text-amber-200">Editing {editing.name} ({editing.code}) — code cannot change.
            <button type="button" className="ml-2 underline" onClick={() => { setEditing(null); setSupplier({ code: '', name: '', gstin: '', paymentTerms: '' }); }}>Cancel edit</button>
          </p>
        ) : null}
        <div className="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-4">
          <label className="block text-sm"><span className={labelCls}>Code *</span>
            <input value={supplier.code} disabled={editing !== null} onChange={(e) => setSupplier({ ...supplier, code: e.target.value })} placeholder="SUP-001" className={inputCls} /></label>
          <label className="block text-sm"><span className={labelCls}>Name *</span>
            <input value={supplier.name} onChange={(e) => setSupplier({ ...supplier, name: e.target.value })} placeholder="Supplier name" className={inputCls} /></label>
          <label className="block text-sm"><span className={labelCls}>GSTIN</span>
            <input value={supplier.gstin} onChange={(e) => setSupplier({ ...supplier, gstin: e.target.value })} className={inputCls} /></label>
          <label className="block text-sm"><span className={labelCls}>Payment terms</span>
            <input value={supplier.paymentTerms} onChange={(e) => setSupplier({ ...supplier, paymentTerms: e.target.value })} placeholder="Net 30" className={inputCls} /></label>
        </div>
        <button type="button" disabled={busy}
          onClick={() => run(async () => {
            if (editing) {
              const r = await updateSupplierAction(editing.id, {
                name: supplier.name, gstin: supplier.gstin,
                paymentTerms: supplier.paymentTerms, contactJson: editing.contactJson,
              });
              if (!r.ok) { setError(r.error ?? 'Supplier not updated.'); return null; }
              setEditing(null);
              setSupplier({ code: '', name: '', gstin: '', paymentTerms: '' });
              return `Supplier ${r.supplier?.name ?? ''} updated.`;
            }
            const r = await createSupplierAction(supplier);
            if (!r.ok) { setError(r.error ?? 'Supplier not created.'); return null; }
            setSupplier({ code: '', name: '', gstin: '', paymentTerms: '' });
            if (r.supplier) setPo((p) => ({ ...p, supplierId: r.supplier!.id }));
            return `Supplier ${r.supplier?.name ?? ''} created.`;
          })}
          className="mt-3 rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50">
          {busy ? 'Saving…' : editing ? 'Save supplier' : 'Create supplier'}
        </button>
      </Dashlet>

      <Dashlet title="2 · Purchase order" pill={{ label: `${draftPOs.length} draft`, tone: 'neutral' }}>
        {skus.length === 0 ? (
          <p className="text-sm text-amber-200">
            No products yet — create a product in Catalog first, then order it here.
          </p>
        ) : (
          <>
            <div className="grid grid-cols-1 gap-2 sm:grid-cols-2 lg:grid-cols-4">
              <label className="block text-sm"><span className={labelCls}>PO number *</span>
                <input value={po.poNumber} onChange={(e) => setPo({ ...po, poNumber: e.target.value })} className={inputCls} /></label>
              <label className="block text-sm"><span className={labelCls}>Supplier *</span>
                <select value={po.supplierId} onChange={(e) => setPo({ ...po, supplierId: e.target.value })} className={inputCls}>
                  <option value="">{activeSuppliers.length === 0 ? "No active supplier — create/reactivate one above" : "Choose supplier"}</option>
                  {activeSuppliers.map((s) => <option key={s.id} value={s.id}>{s.name} ({s.code})</option>)}
                </select></label>
              <label className="block text-sm"><span className={labelCls}>Store *</span>
                <select value={po.storeId} onChange={(e) => setPo({ ...po, storeId: e.target.value })} className={inputCls}>
                  {stores.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
                </select></label>
              <label className="block text-sm"><span className={labelCls}>Expected date</span>
                <input type="date" value={po.expectedDate} onChange={(e) => setPo({ ...po, expectedDate: e.target.value })} className={inputCls} /></label>
            </div>
            <div className="mt-3 space-y-2">
              {lines.map((line, i) => (
                <div key={i} className="grid grid-cols-1 gap-2 sm:grid-cols-4">
                  <label className="block text-sm sm:col-span-2"><span className={labelCls}>Product *</span>
                    <select value={line.skuId} aria-label={`Product line ${i + 1}`}
                      onChange={(e) => setLines(lines.map((l, j) => j === i ? { ...l, skuId: e.target.value } : l))} className={inputCls}>
                      <option value="">Choose product</option>
                      {skus.map((s) => <option key={s.id} value={s.id}>{s.name} ({s.skuCode})</option>)}
                    </select></label>
                  <label className="block text-sm"><span className={labelCls}>Qty *</span>
                    <input type="number" min={0} step="any" value={line.qty} aria-label={`Quantity line ${i + 1}`}
                      onChange={(e) => setLines(lines.map((l, j) => j === i ? { ...l, qty: e.target.value } : l))} className={inputCls} /></label>
                  <label className="block text-sm"><span className={labelCls}>Unit cost ₹ *</span>
                    <input type="number" min={0} step="any" value={line.unitCost} aria-label={`Unit cost line ${i + 1}`}
                      onChange={(e) => setLines(lines.map((l, j) => j === i ? { ...l, unitCost: e.target.value } : l))} className={inputCls} /></label>
                </div>
              ))}
            </div>
            <div className="mt-3 flex flex-wrap gap-2">
              <button type="button" disabled={busy}
                onClick={() => setLines([...lines, { skuId: skus[0]?.id ?? '', qty: '', unitCost: '' }])}
                className="rounded-lg border border-accent px-4 py-2 text-sm font-medium text-accent-soft disabled:opacity-50">
                Add line
              </button>
              <button type="button" disabled={busy}
                onClick={() => run(async () => {
                  const r = await createPurchaseOrderAction({
                    poNumber: po.poNumber,
                    supplierId: po.supplierId,
                    storeId: po.storeId,
                    orderDate,
                    expectedDate: po.expectedDate,
                    lines: lines.map((l) => ({
                      skuId: l.skuId,
                      uomId: skus.find((s) => s.id === l.skuId)?.baseUomId ?? null,
                      qtyOrdered: Number(l.qty),
                      unitCost: Number(l.unitCost),
                    })),
                  });
                  if (!r.ok) { setError(r.error ?? 'Purchase order not created.'); return null; }
                  return `Purchase order ${r.po?.poNumber ?? ''} created as DRAFT — approve + submit it below.`;
                })}
                className="rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50">
                {busy ? 'Saving…' : 'Create purchase order'}
              </button>
            </div>
          </>
        )}
        {draftPOs.length > 0 ? (
          <ul className="mt-4 divide-y divide-slate-800 text-sm">
            {draftPOs.map((draft) => (
              <li key={draft.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <span>
                  <span className="font-semibold text-white">{draft.poNumber}</span>
                  <span className="ml-2 text-slate-400">
                    {suppliers.find((s) => s.id === draft.supplierId)?.name ?? 'Supplier'} · ₹{draft.totalAmount.toLocaleString('en-IN')}
                    {draft.approvedBy ? ' · approved' : ''}
                  </span>
                </span>
                <span className="flex items-center gap-2">
                  <StatusPill tone="amber">{draft.status}</StatusPill>
                  <button type="button" disabled={busy}
                    onClick={() => run(async () => {
                      const r = await approveSubmitPoAction(draft.id);
                      if (!r.ok) { setError(r.error ?? 'Approve/submit failed.'); return null; }
                      return `${draft.poNumber} approved and sent — receive it under Open purchase orders below.`;
                    })}
                    className="rounded-md border border-accent px-3 py-1 text-xs font-medium text-accent-soft disabled:opacity-50">
                    Approve + submit
                  </button>
                  <button type="button" disabled={busy}
                    onClick={() => {
                      if (!window.confirm(`Cancel ${draft.poNumber} (₹${draft.totalAmount.toLocaleString('en-IN')})? It will be marked CANCELLED, not deleted.`)) return;
                      run(async () => {
                        const r = await cancelPoAction(draft.id);
                        if (!r.ok) { setError(r.error ?? 'Cancel failed.'); return null; }
                        return `${draft.poNumber} cancelled.`;
                      });
                    }}
                    className="rounded-md border border-red-900 px-3 py-1 text-xs text-red-300 hover:bg-red-950 disabled:opacity-50">
                    Cancel PO
                  </button>
                </span>
              </li>
            ))}
          </ul>
        ) : null}
      </Dashlet>
    </div>
  );
}
