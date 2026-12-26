// Slice B catalog extras server actions: HSN/tax-slab editors, barcode
// register, variant groups/variants/matrix. catalog.write checked here
// and again by Catalog. Live only — errors are honest, never demo.
'use server';
import { revalidatePath } from 'next/cache';
import { getSessionUser } from '@/lib/auth';
import { hasPermission } from '@/lib/session';
import {
  addSkuBarcode, createHsnMaster, createTaxSlab, createVariant,
  createVariantGroup, deactivateSkuBarcode, generateVariantMatrix,
  listHsnMasters, listSkuBarcodes, listTaxSlabs, listVariantGroups,
  listVariants, updateHsnMaster, updateTaxSlab,
  type HsnMaster, type SkuBarcode, type SkuVariant, type TaxSlab,
  type VariantGroup,
} from '@/lib/catalog-api';

export type ExtrasResult<T = unknown> = {
  ok: boolean; error?: string; note?: string; data?: T;
};
async function requireWrite(): Promise<string | null> {
  const s = await getSessionUser();
  if (!s) return 'Your sign-in has expired — log in again.';
  return hasPermission(s, 'catalog.write')
    ? null : 'You do not have permission for this step (catalog.write).';
}
const bad = <T,>(error: string): ExtrasResult<T> => ({ ok: false, error });
const optNum = (v: string): number | null | undefined =>
  v.trim() === '' ? null : Number.isFinite(Number(v)) ? Number(v) : undefined;

function done<T>(r: { ok: boolean; error?: string; data: T | null }, note: string): ExtrasResult<T> {
  if (r.ok) { revalidatePath('/app/catalog'); revalidatePath('/app/catalog/skus'); }
  return { ok: r.ok, error: r.error, note: r.ok ? note : undefined, data: r.data ?? undefined };
}

export async function saveHsnAction(input: {
  id: string; hsnCode: string; description: string; gstRate: string;
}): Promise<ExtrasResult<HsnMaster | boolean>> {
  const d = await requireWrite(); if (d) return bad(d);
  const gstRate = optNum(input.gstRate);
  if (gstRate === undefined) return bad('GST rate must be a number or empty.');
  const description = input.description.trim() || null;
  if (input.id) return done(await updateHsnMaster(input.id, { description, gstRate }), 'HSN master saved.');
  if (!input.hsnCode.trim()) return bad('Give the HSN code.');
  return done(await createHsnMaster({ hsnCode: input.hsnCode.trim(), description, gstRate }), 'HSN master created.');
}

export async function saveTaxSlabAction(input: {
  id: string; code: string; cgstRate: string; sgstRate: string; igstRate: string;
  effectiveFrom: string; effectiveTo: string;
}): Promise<ExtrasResult<TaxSlab | boolean>> {
  const d = await requireWrite(); if (d) return bad(d);
  const cgstRate = optNum(input.cgstRate);
  const sgstRate = optNum(input.sgstRate);
  const igstRate = optNum(input.igstRate);
  if ([cgstRate, sgstRate, igstRate].includes(undefined)) return bad('Rates must be numbers or empty.');
  if (input.id) {
    return done(await updateTaxSlab(input.id, {
      cgstRate: cgstRate ?? null, sgstRate: sgstRate ?? null, igstRate: igstRate ?? null,
      endDate: input.effectiveTo || null,
    }), 'Tax slab saved.');
  }
  if (!input.code.trim()) return bad('Give the tax slab a code.');
  return done(await createTaxSlab({
    code: input.code.trim().toUpperCase(),
    cgstRate: cgstRate ?? null, sgstRate: sgstRate ?? null, igstRate: igstRate ?? null,
    effectiveFrom: input.effectiveFrom || null, effectiveTo: input.effectiveTo || null,
  }), 'Tax slab created.');
}

/** Paged HSN/tax load with search. Backend lists page/pageSize only (no
 * search param), so search scans up to 10×100 rows and filters here —
 * labelled honestly in the UI; plain paging is true server paging. */
export async function loadHsnAction(page: number, search: string): Promise<
  ExtrasResult<{ items: HsnMaster[]; total: number; scanned?: number }>> {
  const pageSize = 20;
  if (!search.trim()) {
    const r = await listHsnMasters(page, pageSize);
    if (!r.live || !r.data) return bad(`HSN masters could not be loaded (${r.kind} ${r.status}).`);
    return { ok: true, data: { items: r.data.items, total: r.data.total } };
  }
  const all: HsnMaster[] = [];
  for (let p = 1; p <= 10; p++) {
    const r = await listHsnMasters(p, 100);
    if (!r.live || !r.data) return bad(`HSN search failed (${r.kind} ${r.status}).`);
    all.push(...r.data.items);
    if (r.data.items.length < 100) break;
  }
  const q = search.trim().toLowerCase();
  const matches = all.filter((h) =>
    h.hsnCode.toLowerCase().includes(q) || (h.description ?? '').toLowerCase().includes(q));
  return { ok: true, data: { items: matches.slice((page - 1) * pageSize, page * pageSize), total: matches.length, scanned: all.length } };
}

export async function loadTaxSlabsAction(page: number, search: string): Promise<
  ExtrasResult<{ items: TaxSlab[]; total: number; scanned?: number }>> {
  const pageSize = 20;
  if (!search.trim()) {
    const r = await listTaxSlabs(page, pageSize);
    if (!r.live || !r.data) return bad(`Tax slabs could not be loaded (${r.kind} ${r.status}).`);
    return { ok: true, data: { items: r.data.items, total: r.data.total } };
  }
  const all: TaxSlab[] = [];
  for (let p = 1; p <= 10; p++) {
    const r = await listTaxSlabs(p, 100);
    if (!r.live || !r.data) return bad(`Tax slab search failed (${r.kind} ${r.status}).`);
    all.push(...r.data.items);
    if (r.data.items.length < 100) break;
  }
  const q = search.trim().toLowerCase();
  const matches = all.filter((s) => s.code.toLowerCase().includes(q));
  return { ok: true, data: { items: matches.slice((page - 1) * pageSize, page * pageSize), total: matches.length, scanned: all.length } };
}

export async function loadBarcodesAction(skuId: string): Promise<ExtrasResult<SkuBarcode[]>> {
  if (!skuId) return bad('Choose a product first.');
  const r = await listSkuBarcodes(skuId, 1, 100);
  if (!r.live || !r.data) return bad(`Barcodes could not be loaded (${r.kind} ${r.status}).`);
  return { ok: true, data: r.data.items };
}
export async function addBarcodeAction(input: {
  skuId: string; barcode: string; kind: string; qtyMultiplier: string; uomCode: string;
}): Promise<ExtrasResult<SkuBarcode>> {
  const d = await requireWrite(); if (d) return bad(d);
  if (!input.skuId || !input.barcode.trim()) return bad('Choose a product and enter the barcode.');
  const qtyMultiplier = Number(input.qtyMultiplier || '1');
  if (!Number.isFinite(qtyMultiplier) || qtyMultiplier <= 0) return bad('Qty multiplier must be above zero.');
  return done(await addSkuBarcode(input.skuId, {
    barcode: input.barcode.trim(), kind: input.kind || 'UNIT',
    qtyMultiplier, uomCode: input.uomCode.trim() || null,
  }), 'Barcode added.');
}
export async function deactivateBarcodeAction(barcodeId: string): Promise<ExtrasResult<SkuBarcode>> {
  const d = await requireWrite(); if (d) return bad(d);
  return done(await deactivateSkuBarcode(barcodeId), 'Barcode deactivated.');
}

export async function loadVariantGroupsAction(): Promise<ExtrasResult<VariantGroup[]>> {
  const r = await listVariantGroups(1, 100);
  if (!r.live || !r.data) return bad(`Variant groups could not be loaded (${r.kind} ${r.status}).`);
  return { ok: true, data: r.data.items };
}
export async function createVariantGroupAction(name: string, description: string): Promise<ExtrasResult<VariantGroup>> {
  const d = await requireWrite(); if (d) return bad(d);
  if (!name.trim()) return bad('Give the variant group a name.');
  return done(await createVariantGroup({ name: name.trim(), description: description.trim() || null }), 'Variant group created.');
}
export async function loadVariantsAction(groupId: string): Promise<ExtrasResult<SkuVariant[]>> {
  if (!groupId) return bad('Choose a variant group first.');
  const r = await listVariants(groupId, 1, 100);
  if (!r.live || !r.data) return bad(`Variants could not be loaded (${r.kind} ${r.status}).`);
  return { ok: true, data: r.data.items };
}
export async function addVariantAction(input: {
  groupId: string; skuId: string; attributeName: string; attributeValue: string;
}): Promise<ExtrasResult<SkuVariant>> {
  const d = await requireWrite(); if (d) return bad(d);
  if (!input.groupId || !input.skuId || !input.attributeName.trim())
    return bad('Group, product and attribute name are required.');
  return done(await createVariant(input.groupId, {
    skuId: input.skuId, attributeName: input.attributeName.trim(),
    attributeValue: input.attributeValue.trim() || null,
  }), 'Variant added.');
}
/** Variant matrix: axes text, one axis per line "Size: S, M, L". */
export async function variantMatrixAction(parentSkuId: string, axesText: string): Promise<ExtrasResult<{ children: number; skippedExisting: number }>> {
  const d = await requireWrite(); if (d) return bad(d);
  if (!parentSkuId) return bad('Choose the parent product.');
  const axes = axesText.split('\n').map((l) => l.trim()).filter(Boolean).map((line) => {
    const [name, rest] = line.split(':');
    return { name: (name ?? '').trim(), values: (rest ?? '').split(',').map((v) => v.trim()).filter(Boolean) };
  });
  if (axes.length === 0 || axes.some((a) => !a.name || a.values.length === 0))
    return bad('Enter axes, one per line: Size: S, M, L');
  const r = await generateVariantMatrix(parentSkuId, axes);
  if (!r.ok || !r.data) return bad(r.error ?? 'Variant matrix was not generated.');
  revalidatePath('/app/catalog/skus');
  return {
    ok: true,
    note: `Variant matrix generated: ${r.data.children.length} child product(s), ${r.data.skippedExisting} already existed.`,
    data: { children: r.data.children.length, skippedExisting: r.data.skippedExisting },
  };
}
