// Server Actions for Prices (Catalog → Prices). Live only — write
// actions return honest API errors, never demo fallback.
'use server';

import { revalidatePath } from 'next/cache';

import {
  activatePriceList,
  createPriceList,
  setPrice,
  type PriceList,
  type PriceListItem,
} from '@/lib/pricing-api';

export type PriceListActionResult = {
  ok: boolean;
  priceList: PriceList | null;
  error?: string;
};

export type SetPriceActionResult = {
  ok: boolean;
  item: PriceListItem | null;
  error?: string;
};

export async function createPriceListAction(input: {
  code: string;
  name: string;
  scope: string;
  storeId: string;
}): Promise<PriceListActionResult> {
  const code = input.code.trim();
  const name = input.name.trim();
  if (!code || !name) {
    return { ok: false, priceList: null, error: 'Price list code and name are required.' };
  }
  if (input.scope === 'STORE' && !input.storeId) {
    return { ok: false, priceList: null, error: 'Choose a store for a store price list.' };
  }
  const created = await createPriceList({
    code,
    name,
    scope: input.scope,
    storeId: input.scope === 'STORE' ? input.storeId : null,
    currency: 'INR',
    effectiveFrom: null,
    effectiveTo: null,
  });
  if (!created.ok || created.data === null) {
    return { ok: false, priceList: null, error: created.error };
  }
  // Activate immediately so prices set in it are effective at the till.
  let priceList = created.data;
  if (priceList.status !== 'ACTIVE') {
    const activated = await activatePriceList(priceList.id);
    if (!activated.ok) {
      return { ok: false, priceList, error: activated.error };
    }
    priceList = activated.data ?? priceList;
  }
  revalidatePath('/app/catalog/prices');
  revalidatePath('/app/catalog');
  return { ok: true, priceList };
}

export async function activatePriceListAction(
  id: string,
): Promise<PriceListActionResult> {
  const activated = await activatePriceList(id);
  if (!activated.ok || activated.data === null) {
    return { ok: false, priceList: null, error: activated.error };
  }
  revalidatePath('/app/catalog/prices');
  return { ok: true, priceList: activated.data };
}

export async function setPriceAction(input: {
  priceListId: string;
  skuId: string;
  mrp: string;
  sellingPrice: string;
  validFrom: string;
}): Promise<SetPriceActionResult> {
  if (!input.priceListId) return { ok: false, item: null, error: 'Choose a price list.' };
  if (!input.skuId) return { ok: false, item: null, error: 'Choose a product.' };
  const sellingPrice = Number(input.sellingPrice);
  if (!Number.isFinite(sellingPrice) || sellingPrice <= 0) {
    return { ok: false, item: null, error: 'Selling price must be above zero.' };
  }
  const mrp = input.mrp.trim() === '' ? null : Number(input.mrp);
  if (mrp !== null && (!Number.isFinite(mrp) || mrp < sellingPrice)) {
    return { ok: false, item: null, error: 'MRP cannot be below the selling price.' };
  }
  const set = await setPrice({
    priceListId: input.priceListId,
    skuId: input.skuId,
    mrp,
    sellingPrice,
    validFrom: input.validFrom,
    validTo: null,
    reason: 'Set from Catalog Prices screen',
  });
  if (!set.ok || set.data === null) {
    return { ok: false, item: null, error: set.error };
  }
  revalidatePath('/app/catalog/prices');
  return { ok: true, item: set.data };
}
