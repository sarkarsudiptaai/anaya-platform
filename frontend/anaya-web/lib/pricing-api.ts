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

// ---- Slice B: archive, promotions, discount rules, price-change
// approval flow, effective price + history (PricingPermissions read/write).
export type Promotion = {
  id: string; code: string; name: string; promotionType: string | null;
  startsAt: string | null; endsAt: string | null; status: string; version: number;
};
export type PromotionSku = { id: string; promotionId: string; skuId: string; discountType: string; value: number };
export type DiscountRule = {
  id: string; code: string; name: string; discountType: string; value: number;
  maxDiscountAmount: number | null; validFrom: string | null; validTo: string | null; status: string; version: number;
};
export type PriceChangeRequest = {
  id: string; skuId: string; oldPrice: number | null; newPrice: number;
  reason: string | null; requestedBy: string | null; status: string;
  approvedBy: string | null; marginCheckPassed: boolean | null; createdAt: string; version: number;
};
export type EffectivePrice = {
  skuId: string; priceListId: string | null; priceListCode: string | null;
  mrp: number | null; sellingPrice: number; discountAmount: number;
  finalPrice: number; appliedPromotionCode: string | null; asOf: string;
};
export type PriceHistory = {
  id: string; skuId: string; priceListId: string | null;
  oldPrice: number | null; newPrice: number | null; reason: string | null; createdAt: string;
};
export const archivePriceList = (id: string) => mutate<PriceList>(`/pricing/api/PriceLists/${id}/archive`);
export async function listPriceListItemsPaged(priceListId: string, page = 1, pageSize = 20) {
  return get<Paged<PriceListItem>>(`/pricing/api/PriceLists/${priceListId}/items?page=${page}&pageSize=${pageSize}`);
}
export const listPromotions = (page = 1, pageSize = 50) =>
  get<Paged<Promotion>>(`/pricing/api/Promotions?page=${page}&pageSize=${pageSize}`);
export const createPromotion = (b: unknown) => mutate<Promotion>('/pricing/api/Promotions', b);
export const promotionAction = (id: string, verb: 'activate' | 'end' | 'cancel') =>
  mutate<Promotion>(`/pricing/api/Promotions/${id}/${verb}`);
export const listPromotionSkus = (id: string) =>
  get<Paged<PromotionSku>>(`/pricing/api/Promotions/${id}/skus?page=1&pageSize=100`);
export const addPromotionSku = (id: string, b: { skuId: string; discountType: string; value: number }) =>
  mutate<PromotionSku>(`/pricing/api/Promotions/${id}/skus`, b);
export const listDiscountRules = (page = 1, pageSize = 50) =>
  get<Paged<DiscountRule>>(`/pricing/api/DiscountRules?page=${page}&pageSize=${pageSize}`);
export const createDiscountRule = (b: unknown) => mutate<DiscountRule>('/pricing/api/DiscountRules', b);
export const activateDiscountRule = (id: string) => mutate<DiscountRule>(`/pricing/api/DiscountRules/${id}/activate`);
export const requestPriceChange = (b: { skuId: string; newPrice: number; reason: string | null; marginCheckPassed: boolean | null }) =>
  mutate<PriceChangeRequest>('/pricing/api/PriceChangeRequests', b);
export const listPendingPriceChanges = (page = 1, pageSize = 50) =>
  get<Paged<PriceChangeRequest>>(`/pricing/api/PriceChangeRequests/pending?page=${page}&pageSize=${pageSize}`);
export const approvePriceChange = (id: string, marginCheckPassed: boolean | null) =>
  mutate<PriceChangeRequest>(`/pricing/api/PriceChangeRequests/${id}/approve`, { marginCheckPassed });
export const rejectPriceChange = (id: string) => mutate<PriceChangeRequest>(`/pricing/api/PriceChangeRequests/${id}/reject`);
export const applyPriceChange = (id: string, priceListId: string) =>
  mutate<PriceChangeRequest>(`/pricing/api/PriceChangeRequests/${id}/apply`, { priceListId });
export const getEffectivePrice = (skuId: string, storeId?: string) =>
  get<EffectivePrice>(`/pricing/api/Prices/effective?skuId=${encodeURIComponent(skuId)}${storeId ? `&storeId=${encodeURIComponent(storeId)}` : ''}`);
export const listPriceHistory = (skuId: string, page = 1, pageSize = 20) =>
  get<Paged<PriceHistory>>(`/pricing/api/Prices/history?skuId=${encodeURIComponent(skuId)}&page=${page}&pageSize=${pageSize}`);
