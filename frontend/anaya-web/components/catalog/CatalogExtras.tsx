// Slice B catalog extras: HSN + tax-slab editors (search + pagination
// beyond 100), barcode register editor, variant group/variant/matrix
// editor. Live only; writes gated on catalog.write.
'use client';
import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { useRouter } from 'next/navigation';
import type { Sku } from '@/lib/api';
import type { HsnMaster, SkuBarcode, SkuVariant, TaxSlab, VariantGroup } from '@/lib/catalog-api';
import { useFormDraft } from '@/lib/draft';
import { pageCount } from '@/lib/list-utils';
import {
  addBarcodeAction, addVariantAction, createVariantGroupAction,
  deactivateBarcodeAction, loadBarcodesAction, loadHsnAction,
  loadTaxSlabsAction, loadVariantGroupsAction, loadVariantsAction,
  saveHsnAction, saveTaxSlabAction, variantMatrixAction, type ExtrasResult,
} from './extras-actions';

const input = 'min-h-[44px] w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn = 'min-h-[44px] rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';
const sec = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const head = 'mb-3 text-base font-semibold text-ink-strong';
function F({ label, children }: { label: string; children: ReactNode }) {
  return <label className="flex flex-col gap-1 text-xs text-slate-400">{label}{children}</label>;
}
function Pager({ page, total, onPage, label }: {
  page: number; total: number; onPage: (p: number) => void; label: string;
}) {
  const pages = pageCount(total, 20);
  return (
    <div className="mt-2 flex flex-wrap items-center gap-2 text-sm">
      <button type="button" className={btn} disabled={page <= 1} onClick={() => onPage(page - 1)}>← Previous</button>
      <span className="text-muted">{label} page {page} of {pages} · {total} rows</span>
      <button type="button" className={btn} disabled={page >= pages} onClick={() => onPage(page + 1)}>Next →</button>
    </div>
  );
}

export default function CatalogExtras({
  canWrite, skus, initialHsn, initialHsnTotal, initialSlabs, initialSlabsTotal,
}: {
  canWrite: boolean; skus: Sku[];
  initialHsn: HsnMaster[]; initialHsnTotal: number;
  initialSlabs: TaxSlab[]; initialSlabsTotal: number;
}) {
  const router = useRouter();
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const [hsnRows, setHsnRows] = useState(initialHsn);
  const [hsnTotal, setHsnTotal] = useState(initialHsnTotal);
  const [hsnPage, setHsnPage] = useState(1);
  const [hsnSearch, setHsnSearch] = useState('');
  const [hsnNote, setHsnNote] = useState<string | null>(null);
  const [hsn, setHsn, clearHsn] = useFormDraft('catalog-hsn',
    { id: '', hsnCode: '', description: '', gstRate: '' });

  const [slabRows, setSlabRows] = useState(initialSlabs);
  const [slabTotal, setSlabTotal] = useState(initialSlabsTotal);
  const [slabPage, setSlabPage] = useState(1);
  const [slabSearch, setSlabSearch] = useState('');
  const [slab, setSlab, clearSlab] = useFormDraft('catalog-tax-slab',
    { id: '', code: '', cgstRate: '', sgstRate: '', igstRate: '', effectiveFrom: '', effectiveTo: '' });

  const [barcodeSku, setBarcodeSku] = useState(skus[0]?.id ?? '');
  const [barcodes, setBarcodes] = useState<SkuBarcode[]>([]);
  const [barcode, setBarcode, clearBarcode] = useFormDraft('catalog-barcode',
    { barcode: '', kind: 'UNIT', qtyMultiplier: '1', uomCode: '' });

  const [groups, setGroups] = useState<VariantGroup[]>([]);
  const [groupId, setGroupId] = useState('');
  const [variants, setVariants] = useState<SkuVariant[]>([]);
  const [groupForm, setGroupForm, clearGroup] = useFormDraft('catalog-variant-group',
    { name: '', description: '' });
  const [variantForm, setVariantForm, clearVariant] = useFormDraft('catalog-variant',
    { skuId: '', attributeName: '', attributeValue: '' });
  const [matrix, setMatrix, clearMatrix] = useFormDraft('catalog-variant-matrix',
    { parentSkuId: '', axesText: 'Size: S, M, L\nColour: Red, Blue' });

  async function run<T>(work: () => Promise<ExtrasResult<T>>, clear?: () => void): Promise<ExtrasResult<T>> {
    setBusy(true); setError(null); setNote(null);
    try {
      const r = await work();
      if (!r.ok) setError(r.error ?? 'That did not go through.');
      else { if (r.note) setNote(r.note); clear?.(); router.refresh(); }
      return r;
    } catch {
      setError('Could not reach the Anaya services.');
      return { ok: false };
    } finally { setBusy(false); }
  }

  const loadHsn = useCallback(async (page: number, search: string) => {
    const r = await loadHsnAction(page, search);
    if (r.ok && r.data) {
      setHsnRows(r.data.items); setHsnTotal(r.data.total); setHsnPage(page);
      setHsnNote(r.data.scanned !== undefined
        ? `Search scanned ${r.data.scanned} HSN rows (backend has no HSN search parameter).` : null);
    } else setError(r.error ?? 'HSN load failed.');
  }, []);
  const loadSlabs = useCallback(async (page: number, search: string) => {
    const r = await loadTaxSlabsAction(page, search);
    if (r.ok && r.data) { setSlabRows(r.data.items); setSlabTotal(r.data.total); setSlabPage(page); }
    else setError(r.error ?? 'Tax slab load failed.');
  }, []);
  const loadBarcodes = useCallback(async (skuId: string) => {
    if (!skuId) { setBarcodes([]); return; }
    const r = await loadBarcodesAction(skuId);
    if (r.ok && r.data) setBarcodes(r.data);
    else setError(r.error ?? 'Barcode load failed.');
  }, []);
  const loadGroups = useCallback(async () => {
    const r = await loadVariantGroupsAction();
    if (r.ok && r.data) setGroups(r.data);
  }, []);
  const loadVariants = useCallback(async (gid: string) => {
    if (!gid) { setVariants([]); return; }
    const r = await loadVariantsAction(gid);
    if (r.ok && r.data) setVariants(r.data);
    else setError(r.error ?? 'Variant load failed.');
  }, []);

  useEffect(() => { const id = setTimeout(() => void loadGroups(), 0); return () => clearTimeout(id); }, [loadGroups]);
  useEffect(() => { const id = setTimeout(() => void loadBarcodes(barcodeSku), 0); return () => clearTimeout(id); }, [barcodeSku, loadBarcodes]);

  const skuLabel = (id: string) => {
    const s = skus.find((x) => x.id === id);
    return s ? `${s.skuCode} · ${s.name}` : id;
  };

  return (
    <div>
      <h2 className="mb-2 text-xl font-semibold text-ink-strong">Tax, barcodes &amp; variants</h2>
      {!canWrite ? <p className="mb-3 text-sm text-amber-200">Viewing only — editing needs catalog.write.</p> : null}
      {error ? <p role="alert" className="mb-3 rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">{error}</p> : null}
      {note ? <p role="status" className="mb-3 rounded-lg border border-emerald-900 bg-emerald-950/60 px-4 py-3 text-sm text-emerald-200">{note}</p> : null}

      <section className={sec} aria-label="HSN masters editor">
        <h3 className={head}>HSN masters</h3>
        <form className="mb-3 flex flex-wrap gap-2" onSubmit={(e) => { e.preventDefault(); void loadHsn(1, hsnSearch); }}>
          <label className="min-w-[220px] flex-1"><span className="sr-only">Search HSN</span>
            <input type="search" className={input} value={hsnSearch} placeholder="Search HSN code or description…"
              onChange={(e) => setHsnSearch(e.target.value)} /></label>
          <button type="submit" className={btn}>Search</button>
          {hsnSearch ? <button type="button" className={btn} onClick={() => { setHsnSearch(''); void loadHsn(1, ''); }}>Clear</button> : null}
        </form>
        {hsnNote ? <p className="mb-2 text-xs text-muted">{hsnNote}</p> : null}
        <ul className="divide-y divide-slate-800 text-sm">
          {hsnRows.map((h) => (
            <li key={h.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
              <span><strong className="text-white">{h.hsnCode}</strong>
                <span className="ml-2 text-slate-400">{h.description ?? '—'} · GST {h.gstRate === null ? 'not set' : `${h.gstRate}%`}</span></span>
              {canWrite ? <button type="button" className={btn} onClick={() =>
                setHsn({ id: h.id, hsnCode: h.hsnCode, description: h.description ?? '', gstRate: h.gstRate === null ? '' : String(h.gstRate) })}>Edit</button> : null}
            </li>))}
        </ul>
        {hsnRows.length === 0 ? <p className="text-sm text-slate-400">No HSN masters on this page.</p> : null}
        <Pager page={hsnPage} total={hsnTotal} label="HSN" onPage={(p) => void loadHsn(p, hsnSearch)} />
        {canWrite ? (
          <div className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-3">
            <F label="HSN code"><input className={input} value={hsn.hsnCode} disabled={Boolean(hsn.id)}
              onChange={(e) => setHsn({ ...hsn, hsnCode: e.target.value })} /></F>
            <F label="Description"><input className={input} value={hsn.description}
              onChange={(e) => setHsn({ ...hsn, description: e.target.value })} /></F>
            <F label="GST %"><input type="number" min={0} step="any" className={input} value={hsn.gstRate}
              onChange={(e) => setHsn({ ...hsn, gstRate: e.target.value })} /></F>
            <button type="button" className={btn} disabled={busy} onClick={async () => {
              const r = await run(() => saveHsnAction(hsn), clearHsn);
              if (r.ok) void loadHsn(hsnPage, hsnSearch);
            }}>{hsn.id ? 'Save HSN' : 'Create HSN'}</button>
            {hsn.id ? <button type="button" className={btn} onClick={() => setHsn({ id: '', hsnCode: '', description: '', gstRate: '' })}>New instead</button> : null}
          </div>
        ) : null}
      </section>

      <section className={sec} aria-label="Tax slabs editor">
        <h3 className={head}>Tax slabs</h3>
        <form className="mb-3 flex flex-wrap gap-2" onSubmit={(e) => { e.preventDefault(); void loadSlabs(1, slabSearch); }}>
          <label className="min-w-[220px] flex-1"><span className="sr-only">Search tax slabs</span>
            <input type="search" className={input} value={slabSearch} placeholder="Search slab code…"
              onChange={(e) => setSlabSearch(e.target.value)} /></label>
          <button type="submit" className={btn}>Search</button>
          {slabSearch ? <button type="button" className={btn} onClick={() => { setSlabSearch(''); void loadSlabs(1, ''); }}>Clear</button> : null}
        </form>
        <ul className="divide-y divide-slate-800 text-sm">
          {slabRows.map((s) => (
            <li key={s.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
              <span><strong className="text-white">{s.code}</strong>
                <span className="ml-2 text-slate-400">
                  CGST {s.cgstRate ?? '—'}% · SGST {s.sgstRate ?? '—'}% · IGST {s.igstRate ?? '—'}%
                  {s.effectiveFrom ? ` · from ${s.effectiveFrom}` : ''}{s.effectiveTo ? ` to ${s.effectiveTo}` : ''}
                </span></span>
              {canWrite ? <button type="button" className={btn} onClick={() => setSlab({
                id: s.id, code: s.code,
                cgstRate: s.cgstRate === null ? '' : String(s.cgstRate),
                sgstRate: s.sgstRate === null ? '' : String(s.sgstRate),
                igstRate: s.igstRate === null ? '' : String(s.igstRate),
                effectiveFrom: s.effectiveFrom ?? '', effectiveTo: s.effectiveTo ?? '',
              })}>Edit</button> : null}
            </li>))}
        </ul>
        {slabRows.length === 0 ? <p className="text-sm text-slate-400">No tax slabs on this page.</p> : null}
        <Pager page={slabPage} total={slabTotal} label="Tax slabs" onPage={(p) => void loadSlabs(p, slabSearch)} />
        {canWrite ? (
          <div className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-3">
            <F label="Code"><input className={input} value={slab.code} disabled={Boolean(slab.id)}
              onChange={(e) => setSlab({ ...slab, code: e.target.value })} /></F>
            <F label="CGST %"><input type="number" min={0} step="any" className={input} value={slab.cgstRate}
              onChange={(e) => setSlab({ ...slab, cgstRate: e.target.value })} /></F>
            <F label="SGST %"><input type="number" min={0} step="any" className={input} value={slab.sgstRate}
              onChange={(e) => setSlab({ ...slab, sgstRate: e.target.value })} /></F>
            <F label="IGST %"><input type="number" min={0} step="any" className={input} value={slab.igstRate}
              onChange={(e) => setSlab({ ...slab, igstRate: e.target.value })} /></F>
            <F label="Effective from"><input type="date" className={input} value={slab.effectiveFrom} disabled={Boolean(slab.id)}
              onChange={(e) => setSlab({ ...slab, effectiveFrom: e.target.value })} /></F>
            <F label="Effective to / end date"><input type="date" className={input} value={slab.effectiveTo}
              onChange={(e) => setSlab({ ...slab, effectiveTo: e.target.value })} /></F>
            <button type="button" className={btn} disabled={busy} onClick={async () => {
              const r = await run(() => saveTaxSlabAction(slab), clearSlab);
              if (r.ok) void loadSlabs(slabPage, slabSearch);
            }}>{slab.id ? 'Save tax slab' : 'Create tax slab'}</button>
            {slab.id ? <button type="button" className={btn} onClick={() =>
              setSlab({ id: '', code: '', cgstRate: '', sgstRate: '', igstRate: '', effectiveFrom: '', effectiveTo: '' })}>New instead</button> : null}
          </div>
        ) : null}
      </section>

      <section className={sec} aria-label="Barcode editor">
        <h3 className={head}>Barcode register</h3>
        <F label="Product">
          <select className={input} value={barcodeSku} onChange={(e) => setBarcodeSku(e.target.value)}>
            <option value="">Choose product</option>
            {skus.map((s) => <option key={s.id} value={s.id}>{s.skuCode} · {s.name}</option>)}
          </select>
        </F>
        <ul className="mt-3 divide-y divide-slate-800 text-sm">
          {barcodes.map((b) => (
            <li key={b.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
              <span><strong className="text-white">{b.barcode}</strong>
                <span className="ml-2 text-slate-400">{b.kind} · ×{b.qtyMultiplier}{b.uomCode ? ` ${b.uomCode}` : ''} · {b.isActive ? 'ACTIVE' : 'INACTIVE'}</span></span>
              {canWrite && b.isActive ? (
                <button type="button" className={btn} disabled={busy} onClick={async () => {
                  const r = await run(() => deactivateBarcodeAction(b.id));
                  if (r.ok) void loadBarcodes(barcodeSku);
                }}>Deactivate</button>
              ) : null}
            </li>))}
        </ul>
        {barcodeSku && barcodes.length === 0 ? <p className="text-sm text-slate-400">No barcodes registered for this product yet.</p> : null}
        {canWrite ? (
          <div className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-4">
            <F label="Barcode"><input className={input} value={barcode.barcode}
              onChange={(e) => setBarcode({ ...barcode, barcode: e.target.value })} /></F>
            <F label="Kind"><select className={input} value={barcode.kind}
              onChange={(e) => setBarcode({ ...barcode, kind: e.target.value })}>
              <option value="UNIT">UNIT</option><option value="CASE">CASE</option>
              <option value="WEIGHT">WEIGHT</option><option value="PRICE">PRICE</option></select></F>
            <F label="Qty multiplier"><input type="number" min={0} step="any" className={input} value={barcode.qtyMultiplier}
              onChange={(e) => setBarcode({ ...barcode, qtyMultiplier: e.target.value })} /></F>
            <F label="UoM code"><input className={input} value={barcode.uomCode}
              onChange={(e) => setBarcode({ ...barcode, uomCode: e.target.value })} /></F>
            <button type="button" className={btn} disabled={busy || !barcodeSku} onClick={async () => {
              const r = await run(() => addBarcodeAction({ skuId: barcodeSku, ...barcode }), clearBarcode);
              if (r.ok) void loadBarcodes(barcodeSku);
            }}>Add barcode</button>
          </div>
        ) : null}
      </section>

      <section className={sec} aria-label="Variant editor">
        <h3 className={head}>Variants</h3>
        <div className="grid grid-cols-1 gap-2 sm:grid-cols-3">
          <F label="Variant group">
            <select className={input} value={groupId}
              onChange={(e) => { setGroupId(e.target.value); void loadVariants(e.target.value); }}>
              <option value="">Choose group</option>
              {groups.map((g) => <option key={g.id} value={g.id}>{g.name}</option>)}
            </select>
          </F>
          {canWrite ? (<>
            <F label="New group name"><input className={input} value={groupForm.name}
              onChange={(e) => setGroupForm({ ...groupForm, name: e.target.value })} /></F>
            <F label="Description"><input className={input} value={groupForm.description}
              onChange={(e) => setGroupForm({ ...groupForm, description: e.target.value })} /></F>
            <button type="button" className={btn} disabled={busy} onClick={async () => {
              const r = await run(() => createVariantGroupAction(groupForm.name, groupForm.description), clearGroup);
              if (r.ok) void loadGroups();
            }}>Create group</button>
          </>) : null}
        </div>
        <ul className="mt-3 divide-y divide-slate-800 text-sm">
          {variants.map((v) => (
            <li key={v.id} className="py-2">
              <strong className="text-white">{skuLabel(v.skuId)}</strong>
              <span className="ml-2 text-slate-400">{v.attributeName}: {v.attributeValue ?? '—'}</span>
            </li>))}
        </ul>
        {groupId && variants.length === 0 ? <p className="text-sm text-slate-400">No variants in this group yet.</p> : null}
        {canWrite ? (
          <div className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-3">
            <F label="Product"><select className={input} value={variantForm.skuId}
              onChange={(e) => setVariantForm({ ...variantForm, skuId: e.target.value })}>
              <option value="">Choose product</option>
              {skus.map((s) => <option key={s.id} value={s.id}>{s.skuCode} · {s.name}</option>)}
            </select></F>
            <F label="Attribute"><input className={input} value={variantForm.attributeName} placeholder="Size"
              onChange={(e) => setVariantForm({ ...variantForm, attributeName: e.target.value })} /></F>
            <F label="Value"><input className={input} value={variantForm.attributeValue} placeholder="M"
              onChange={(e) => setVariantForm({ ...variantForm, attributeValue: e.target.value })} /></F>
            <button type="button" className={btn} disabled={busy || !groupId} onClick={async () => {
              const r = await run(() => addVariantAction({ groupId, ...variantForm }), clearVariant);
              if (r.ok) void loadVariants(groupId);
            }}>Add variant</button>
          </div>
        ) : null}

        <h4 className="mb-2 mt-6 text-sm font-semibold text-ink-strong">Variant matrix generator</h4>
        <p className="mb-2 text-sm text-muted">
          Pick a parent product and list axes — child products are generated
          for every combination (existing ones are skipped, never duplicated).
        </p>
        {canWrite ? (
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
            <F label="Parent product"><select className={input} value={matrix.parentSkuId}
              onChange={(e) => setMatrix({ ...matrix, parentSkuId: e.target.value })}>
              <option value="">Choose parent product</option>
              {skus.map((s) => <option key={s.id} value={s.id}>{s.skuCode} · {s.name}</option>)}
            </select></F>
            <F label="Axes (one per line: Name: value, value)">
              <textarea className={input} rows={3} value={matrix.axesText}
                onChange={(e) => setMatrix({ ...matrix, axesText: e.target.value })} />
            </F>
            <button type="button" className={btn} disabled={busy}
              onClick={() => run(() => variantMatrixAction(matrix.parentSkuId, matrix.axesText), clearMatrix)}>
              Generate matrix</button>
          </div>
        ) : <p className="text-sm text-muted">Read-only — needs catalog.write.</p>}
      </section>
    </div>
  );
}
