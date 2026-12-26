// Server-only typed client for Pricing (service 5003) price lists and
// price setting, through the Gateway. Shapes copied from Pricing DTOs:
// PriceListResponse / PriceListItemResponse; routes api/[controller] →
// /pricing/api/PriceLists, /pricing/api/Prices/set (case-insensitive).
// pricing.read to view, pricing.write to create/activate/set.
import 'server-only';

import { gatewayFetch, gatewayJson } from './gateway';
import type { ApiResult, Paged } from './api';
import type { MutationResult } from './procurement-api';

export type PriceList = {
  id: string;
  code: string;
  name: string;
  scope: string;
  storeId: string | null;
  currency: string;
  status: string;
  effectiveFrom: string | null;
  effectiveTo: string | null;
};

export type PriceListItem = {
  id: string;
  priceListId: string;
  skuId: string;
  mrp: number | null;
  sellingPrice: number | null;
  validFrom: string;
  validTo: string | null;
};

async function get<T>(path: string): Promise<ApiResult<T>> {
  let result: Awaited<ReturnType<typeof gatewayJson<T>>>;
  try {
    result = await gatewayJson<T>(path);
  } catch {
    return { live: false, status: 0, kind: 'unreachable', data: null };
  }
  if (!result.ok || result.data === null) {
    return { live: false, status: result.status, kind: result.kind, data: null };
  }
  return { live: true, status: result.status, kind: 'live', data: result.data };
}

async function mutate<T>(path: string, body?: unknown): Promise<MutationResult<T>> {
  let res: Response;
  try {
    res = await gatewayFetch(path, {
      method: 'POST',
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch {
    return { ok: false, status: 0, data: null, error: 'Could not reach the Anaya services.' };
  }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const parsed = (await res.json()) as { detail?: unknown; title?: unknown };
      if (typeof parsed.detail === 'string') detail = parsed.detail;
      else if (typeof parsed.title === 'string') detail = parsed.title;
    } catch { /* status message below */ }
    const fallback =
      res.status === 401 ? 'Your sign-in has expired — log in again.'
      : res.status === 403 ? 'You do not have permission for this step.'
      : res.status === 409 ? 'Already exists — try another code.'
      : `The services answered ${res.status}.`;
    return { ok: false, status: res.status, data: null, error: detail ?? fallback };
  }
  const data = (await res.json()) as T;
  return { ok: true, status: res.status, data };
}

export async function listPriceLists(): Promise<ApiResult<PriceList[]>> {
  const result = await get<Paged<PriceList>>('/pricing/api/PriceLists?page=1&pageSize=100');
  if (!result.live || result.data === null) {
    return { live: false, status: result.status, kind: result.kind, data: null };
  }
  return { live: true, status: 200, kind: 'live', data: result.data.items };
}

export async function listPriceListItems(
  priceListId: string,
): Promise<ApiResult<PriceListItem[]>> {
  const result = await get<Paged<PriceListItem>>(
    `/pricing/api/PriceLists/${priceListId}/items?page=1&pageSize=100`,
  );
  if (!result.live || result.data === null) {
    return { live: false, status: result.status, kind: result.kind, data: null };
  }
  return { live: true, status: 200, kind: 'live', data: result.data.items };
}

export function createPriceList(input: {
  code: string;
  name: string;
  scope: string;
  storeId: string | null;
  currency: string | null;
  effectiveFrom: string | null;
  effectiveTo: string | null;
}): Promise<MutationResult<PriceList>> {
  return mutate<PriceList>('/pricing/api/PriceLists', input);
}

export function activatePriceList(id: string): Promise<MutationResult<PriceList>> {
  return mutate<PriceList>(`/pricing/api/PriceLists/${id}/activate`);
}

export function setPrice(input: {
  priceListId: string;
  skuId: string;
  mrp: number | null;
  sellingPrice: number;
  validFrom: string;
  validTo: string | null;
  reason: string | null;
}): Promise<MutationResult<PriceListItem>> {
  return mutate<PriceListItem>('/pricing/api/Prices/set', input);
}
