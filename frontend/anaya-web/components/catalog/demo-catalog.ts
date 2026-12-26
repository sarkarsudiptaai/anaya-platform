// In-memory demo masters for the Catalog screens, used only when the
// gateway is unreachable. The page then carries the "Demo data — backend
// unreachable" badge and every save is marked demo — demo masters are
// never shown as if they were live.
//
// Only the three named demo products are established (Colgate ₹99, Toor
// Dal ₹165, Amul Milk ₹66 — the till's ₹330 bill). No other product names
// or prices are invented: the demo carries exactly those three SKUs. The
// HSN rows use the standard HSN chapters for those goods; their GST rates
// are deliberately left unset — rates are to confirm at M01. Prices do
// NOT live here: a SKU has no price, prices live in Pricing.
import type { Brand, Sku } from '@/lib/api';
import type { Category, HsnMaster, TaxSlab, Uom } from '@/lib/catalog-api';

function now(): string {
  return new Date().toISOString();
}

export const DEMO_BRANDS: Brand[] = [
  { id: 'demo-brand-amul', name: 'Amul', createdAt: now(), updatedAt: now(), version: 1 },
  { id: 'demo-brand-colgate', name: 'Colgate', createdAt: now(), updatedAt: now(), version: 1 },
];

export const DEMO_CATEGORIES: Category[] = [
  { id: 'demo-cat-grocery', code: 'GROCERY', name: 'Grocery', parentId: null, createdAt: now(), updatedAt: now(), version: 1 },
  { id: 'demo-cat-personal-care', code: 'PERSONAL-CARE', name: 'Personal Care', parentId: null, createdAt: now(), updatedAt: now(), version: 1 },
];

export const DEMO_UOMS: Uom[] = [
  { id: 'demo-uom-pcs', code: 'PCS', name: 'Piece', isBase: true, baseUomId: null, conversionFactor: null, createdAt: now(), updatedAt: now(), version: 1 },
  { id: 'demo-uom-kg', code: 'KG', name: 'Kilogram', isBase: true, baseUomId: null, conversionFactor: null, createdAt: now(), updatedAt: now(), version: 1 },
];

export const DEMO_SKUS: Sku[] = [
  {
    id: 'demo-sku-colgate',
    skuCode: 'COLGATE',
    name: 'Colgate Toothpaste 100g',
    categoryId: 'demo-cat-personal-care',
    brandId: 'demo-brand-colgate',
    baseUomId: 'demo-uom-pcs',
    makeOrBuy: 'BUY',
    hsnCode: '3306',
    barcode: 'demo-colgate',
    isActive: true,
    createdAt: now(),
    updatedAt: now(),
    version: 1,
  },
  {
    id: 'demo-sku-toor-dal',
    skuCode: 'TOOR-DAL',
    name: 'Toor Dal',
    categoryId: 'demo-cat-grocery',
    brandId: null,
    baseUomId: 'demo-uom-kg',
    makeOrBuy: 'BUY',
    hsnCode: '0713',
    barcode: 'demo-toor-dal',
    isActive: true,
    createdAt: now(),
    updatedAt: now(),
    version: 1,
  },
  {
    id: 'demo-sku-amul-milk',
    skuCode: 'AMUL-MILK',
    name: 'Amul Milk',
    categoryId: 'demo-cat-grocery',
    brandId: 'demo-brand-amul',
    baseUomId: 'demo-uom-pcs',
    makeOrBuy: 'BUY',
    hsnCode: '0401',
    barcode: 'demo-amul-milk',
    isActive: true,
    createdAt: now(),
    updatedAt: now(),
    version: 1,
  },
];

export const DEMO_TAX_SLABS: TaxSlab[] = [
  {
    id: 'demo-slab-std',
    code: 'STD',
    cgstRate: null,
    sgstRate: null,
    igstRate: null,
    effectiveFrom: null,
    effectiveTo: null,
    createdAt: now(),
    updatedAt: now(),
    version: 1,
  },
];

export const DEMO_HSN_MASTERS: HsnMaster[] = [
  { id: 'demo-hsn-3306', hsnCode: '3306', description: 'Toothpaste', gstRate: null, createdAt: now(), updatedAt: now(), version: 1 },
  { id: 'demo-hsn-0713', hsnCode: '0713', description: 'Dried legumes (toor dal)', gstRate: null, createdAt: now(), updatedAt: now(), version: 1 },
  { id: 'demo-hsn-0401', hsnCode: '0401', description: 'Milk', gstRate: null, createdAt: now(), updatedAt: now(), version: 1 },
];

// Mutable working copies — demo saves land here and are visible until the
// dev server restarts, exactly like the till's demo store.
let brands: Brand[] = DEMO_BRANDS.map((b) => ({ ...b }));
let categories: Category[] = DEMO_CATEGORIES.map((c) => ({ ...c }));
let uoms: Uom[] = DEMO_UOMS.map((u) => ({ ...u }));
let skus: Sku[] = DEMO_SKUS.map((s) => ({ ...s }));

export function getDemoBrands(): Brand[] {
  return brands.map((b) => ({ ...b }));
}

export function getDemoCategories(): Category[] {
  return categories.map((c) => ({ ...c }));
}

export function getDemoUoms(): Uom[] {
  return uoms.map((u) => ({ ...u }));
}

export function getDemoSkus(): Sku[] {
  return skus.map((s) => ({ ...s }));
}

export function getDemoTaxSlabs(): TaxSlab[] {
  return DEMO_TAX_SLABS.map((t) => ({ ...t }));
}

export function getDemoHsnMasters(): HsnMaster[] {
  return DEMO_HSN_MASTERS.map((h) => ({ ...h }));
}

function demoId(prefix: string): string {
  return `demo-${prefix}-${Math.random().toString(36).slice(2, 10)}`;
}

export type DemoSaveResult<T> = { ok: true; item: T } | { ok: false; error: string };

export function demoCreateBrand(name: string): DemoSaveResult<Brand> {
  const trimmed = name.trim();
  if (!trimmed) return { ok: false, error: 'Give the brand a name.' };
  if (brands.some((b) => b.name.toLowerCase() === trimmed.toLowerCase())) {
    return { ok: false, error: `A brand called “${trimmed}” already exists.` };
  }
  const item: Brand = { id: demoId('brand'), name: trimmed, createdAt: now(), updatedAt: now(), version: 1 };
  brands = [...brands, item];
  return { ok: true, item };
}

export function demoUpdateBrand(id: string, name: string): DemoSaveResult<Brand> {
  const trimmed = name.trim();
  if (!trimmed) return { ok: false, error: 'Give the brand a name.' };
  if (brands.some((b) => b.id !== id && b.name.toLowerCase() === trimmed.toLowerCase())) {
    return { ok: false, error: `A brand called “${trimmed}” already exists.` };
  }
  const found = brands.find((b) => b.id === id);
  if (!found) return { ok: false, error: 'That brand no longer exists in the demo data.' };
  const item: Brand = { ...found, name: trimmed, updatedAt: now(), version: found.version + 1 };
  brands = brands.map((b) => (b.id === id ? item : b));
  return { ok: true, item };
}

export function demoDeleteBrand(id: string): DemoSaveResult<null> {
  if (skus.some((s) => s.brandId === id)) {
    return { ok: false, error: 'It is in use by a product, so it cannot be deleted.' };
  }
  if (!brands.some((b) => b.id === id)) {
    return { ok: false, error: 'That brand no longer exists in the demo data.' };
  }
  brands = brands.filter((b) => b.id !== id);
  return { ok: true, item: null };
}

export function demoCreateCategory(input: {
  code: string;
  name: string;
  parentId: string | null;
}): DemoSaveResult<Category> {
  const code = input.code.trim().toUpperCase();
  const name = input.name.trim();
  if (!code) return { ok: false, error: 'Give the category a code.' };
  if (!name) return { ok: false, error: 'Give the category a name.' };
  if (categories.some((c) => c.code.toUpperCase() === code)) {
    return { ok: false, error: `A category with code “${code}” already exists.` };
  }
  if (input.parentId !== null && !categories.some((c) => c.id === input.parentId)) {
    return { ok: false, error: 'Choose a parent category that exists.' };
  }
  const item: Category = { id: demoId('cat'), code, name, parentId: input.parentId, createdAt: now(), updatedAt: now(), version: 1 };
  categories = [...categories, item];
  return { ok: true, item };
}

export function demoUpdateCategory(
  id: string,
  input: { name: string; parentId: string | null },
): DemoSaveResult<Category> {
  const name = input.name.trim();
  if (!name) return { ok: false, error: 'Give the category a name.' };
  if (input.parentId === id) {
    return { ok: false, error: 'A category cannot be its own parent.' };
  }
  if (input.parentId !== null && !categories.some((c) => c.id === input.parentId)) {
    return { ok: false, error: 'Choose a parent category that exists.' };
  }
  const found = categories.find((c) => c.id === id);
  if (!found) return { ok: false, error: 'That category no longer exists in the demo data.' };
  const item: Category = { ...found, name, parentId: input.parentId, updatedAt: now(), version: found.version + 1 };
  categories = categories.map((c) => (c.id === id ? item : c));
  return { ok: true, item };
}

export function demoDeleteCategory(id: string): DemoSaveResult<null> {
  if (skus.some((s) => s.categoryId === id)) {
    return { ok: false, error: 'It is in use by a product, so it cannot be deleted.' };
  }
  if (categories.some((c) => c.parentId === id)) {
    return { ok: false, error: 'It has a child category, so it cannot be deleted.' };
  }
  if (!categories.some((c) => c.id === id)) {
    return { ok: false, error: 'That category no longer exists in the demo data.' };
  }
  categories = categories.filter((c) => c.id !== id);
  return { ok: true, item: null };
}

export function demoCreateUom(input: {
  code: string;
  name: string;
  isBase: boolean;
  baseUomId: string | null;
  conversionFactor: number | null;
}): DemoSaveResult<Uom> {
  const code = input.code.trim().toUpperCase();
  const name = input.name.trim();
  if (!code) return { ok: false, error: 'Give the unit a code.' };
  if (!name) return { ok: false, error: 'Give the unit a name.' };
  if (uoms.some((u) => u.code.toUpperCase() === code)) {
    return { ok: false, error: `A unit with code “${code}” already exists.` };
  }
  if (!input.isBase) {
    if (input.baseUomId === null || !uoms.some((u) => u.id === input.baseUomId)) {
      return { ok: false, error: 'A non-base unit needs a base unit to convert to.' };
    }
    if (input.conversionFactor === null || input.conversionFactor <= 0) {
      return { ok: false, error: 'Give the conversion factor — how many base units one of these is.' };
    }
  }
  const item: Uom = { id: demoId('uom'), code, name, isBase: input.isBase, baseUomId: input.isBase ? null : input.baseUomId, conversionFactor: input.isBase ? null : input.conversionFactor, createdAt: now(), updatedAt: now(), version: 1 };
  uoms = [...uoms, item];
  return { ok: true, item };
}

export function demoUpdateUom(
  id: string,
  input: { name: string; isBase: boolean; baseUomId: string | null; conversionFactor: number | null },
): DemoSaveResult<Uom> {
  const name = input.name.trim();
  if (!name) return { ok: false, error: 'Give the unit a name.' };
  if (!input.isBase) {
    if (input.baseUomId === null || input.baseUomId === id || !uoms.some((u) => u.id === input.baseUomId)) {
      return { ok: false, error: 'A non-base unit needs a base unit to convert to.' };
    }
    if (input.conversionFactor === null || input.conversionFactor <= 0) {
      return { ok: false, error: 'Give the conversion factor — how many base units one of these is.' };
    }
  }
  const found = uoms.find((u) => u.id === id);
  if (!found) return { ok: false, error: 'That unit no longer exists in the demo data.' };
  const item: Uom = { ...found, name, isBase: input.isBase, baseUomId: input.isBase ? null : input.baseUomId, conversionFactor: input.isBase ? null : input.conversionFactor, updatedAt: now(), version: found.version + 1 };
  uoms = uoms.map((u) => (u.id === id ? item : u));
  return { ok: true, item };
}

export function demoDeleteUom(id: string): DemoSaveResult<null> {
  if (skus.some((s) => s.baseUomId === id)) {
    return { ok: false, error: 'It is in use by a product, so it cannot be deleted.' };
  }
  if (uoms.some((u) => u.baseUomId === id)) {
    return { ok: false, error: 'Another unit converts to this one, so it cannot be deleted.' };
  }
  if (!uoms.some((u) => u.id === id)) {
    return { ok: false, error: 'That unit no longer exists in the demo data.' };
  }
  uoms = uoms.filter((u) => u.id !== id);
  return { ok: true, item: null };
}

export function demoCreateSku(input: {
  skuCode: string;
  name: string;
  categoryId: string;
  brandId: string | null;
  baseUomId: string;
  makeOrBuy: string;
  hsnCode: string | null;
  barcode: string | null;
  pluCode?: string | null;
}): DemoSaveResult<Sku> {
  const skuCode = input.skuCode.trim().toUpperCase();
  const name = input.name.trim();
  if (!skuCode) return { ok: false, error: 'Give the product a code.' };
  if (!name) return { ok: false, error: 'Give the product a name.' };
  if (skus.some((s) => s.skuCode.toUpperCase() === skuCode)) {
    return { ok: false, error: `A product with code “${skuCode}” already exists.` };
  }
  if (!categories.some((c) => c.id === input.categoryId)) {
    return { ok: false, error: 'Choose a category that exists.' };
  }
  if (input.brandId !== null && !brands.some((b) => b.id === input.brandId)) {
    return { ok: false, error: 'Choose a brand that exists.' };
  }
  if (!uoms.some((u) => u.id === input.baseUomId)) {
    return { ok: false, error: 'Choose a unit that exists.' };
  }
  if (input.makeOrBuy !== 'MAKE' && input.makeOrBuy !== 'BUY') {
    return { ok: false, error: 'Choose BUY or MAKE.' };
  }
  const item: Sku = {
    id: demoId('sku'),
    skuCode,
    name,
    categoryId: input.categoryId,
    brandId: input.brandId,
    baseUomId: input.baseUomId,
    makeOrBuy: input.makeOrBuy,
    hsnCode: input.hsnCode,
    barcode: input.barcode,
    pluCode: input.pluCode ?? null,
    lifecycleStatus: 'ACTIVE',
    isActive: true,
    createdAt: now(),
    updatedAt: now(),
    version: 1,
  };
  skus = [...skus, item];
  return { ok: true, item };
}

export function demoUpdateSku(
  id: string,
  input: {
    name: string;
    categoryId: string;
    brandId: string | null;
    baseUomId: string;
    makeOrBuy: string;
    hsnCode: string | null;
    barcode: string | null;
    pluCode?: string | null;
  },
): DemoSaveResult<Sku> {
  const name = input.name.trim();
  if (!name) return { ok: false, error: 'Give the product a name.' };
  if (!categories.some((c) => c.id === input.categoryId)) {
    return { ok: false, error: 'Choose a category that exists.' };
  }
  if (input.brandId !== null && !brands.some((b) => b.id === input.brandId)) {
    return { ok: false, error: 'Choose a brand that exists.' };
  }
  if (!uoms.some((u) => u.id === input.baseUomId)) {
    return { ok: false, error: 'Choose a unit that exists.' };
  }
  if (input.makeOrBuy !== 'MAKE' && input.makeOrBuy !== 'BUY') {
    return { ok: false, error: 'Choose BUY or MAKE.' };
  }
  const found = skus.find((s) => s.id === id);
  if (!found) return { ok: false, error: 'That product no longer exists in the demo data.' };
  const item: Sku = { ...found, name, categoryId: input.categoryId, brandId: input.brandId, baseUomId: input.baseUomId, makeOrBuy: input.makeOrBuy, hsnCode: input.hsnCode, barcode: input.barcode, pluCode: input.pluCode === undefined ? found.pluCode ?? null : input.pluCode, updatedAt: now(), version: found.version + 1 };
  skus = skus.map((s) => (s.id === id ? item : s));
  return { ok: true, item };
}

// No demoDeleteSku: SKUs are never hard-deleted, in demo or live —
// deactivate/reactivate only, mirroring the backend contract.

export function demoDeactivateSku(id: string): DemoSaveResult<Sku> {
  const found = skus.find((s) => s.id === id);
  if (!found) return { ok: false, error: 'That product no longer exists in the demo data.' };
  if (!found.isActive) return { ok: false, error: 'That product is already inactive.' };
  const item: Sku = { ...found, isActive: false, updatedAt: now(), version: found.version + 1 };
  skus = skus.map((s) => (s.id === id ? item : s));
  return { ok: true, item };
}

export function demoReactivateSku(id: string): DemoSaveResult<Sku> {
  const found = skus.find((s) => s.id === id);
  if (!found) return { ok: false, error: 'That product no longer exists in the demo data.' };
  if (found.isActive) return { ok: false, error: 'That product is already active.' };
  const item: Sku = { ...found, isActive: true, updatedAt: now(), version: found.version + 1 };
  skus = skus.map((s) => (s.id === id ? item : s));
  return { ok: true, item };
}

/** Reset the demo store to its seed — tests only. */
export function resetDemoCatalog(): void {
  brands = DEMO_BRANDS.map((b) => ({ ...b }));
  categories = DEMO_CATEGORIES.map((c) => ({ ...c }));
  uoms = DEMO_UOMS.map((u) => ({ ...u }));
  skus = DEMO_SKUS.map((s) => ({ ...s }));
}
