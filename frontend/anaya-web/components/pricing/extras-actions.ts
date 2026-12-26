// Slice B pricing extras: promotions, discount rules, price-change
// approval flow, archive, effective price + history. pricing.write for
// writes, pricing.read for lookups; checked here and by Pricing.
'use server';
import { revalidatePath } from 'next/cache';
import { getSessionUser } from '@/lib/auth';
import { hasPermission } from '@/lib/session';
import {
  activateDiscountRule, addPromotionSku, applyPriceChange, approvePriceChange,
  archivePriceList, createDiscountRule, createPromotion, getEffectivePrice,
  listDiscountRules, listPendingPriceChanges, listPriceHistory,
  listPromotionSkus, listPromotions, promotionAction, rejectPriceChange,
  requestPriceChange, type DiscountRule, type EffectivePrice, type PriceChangeRequest,
  type PriceHistory, type Promotion, type PromotionSku,
} from '@/lib/pricing-api';

export type PricingExtrasResult<T = unknown> = {
  ok: boolean; error?: string; note?: string; data?: T;
};
async function require(perm: string): Promise<string | null> {
  const s = await getSessionUser();
  if (!s) return 'Your sign-in has expired — log in again.';
  return hasPermission(s, perm) ? null : `You do not have permission for this step (${perm}).`;
}
const bad = <T,>(error: string): PricingExtrasResult<T> => ({ ok: false, error });
const optNum = (v: string): number | null | undefined =>
  v.trim() === '' ? null : Number.isFinite(Number(v)) ? Number(v) : undefined;
function done<T>(r: { ok: boolean; error?: string; data: T | null }, note: string): PricingExtrasResult<T> {
  if (r.ok) revalidatePath('/app/catalog/prices');
  return { ok: r.ok, error: r.error, note: r.ok ? note : undefined, data: r.data ?? undefined };
}

export async function archivePriceListAction(id: string): Promise<PricingExtrasResult> {
  const d = await require('pricing.write'); if (d) return bad(d);
  return done(await archivePriceList(id), 'Price list archived.');
}
export async function loadPromotionsAction(): Promise<PricingExtrasResult<Promotion[]>> {
  const r = await listPromotions(1, 100);
  if (!r.live || !r.data) return bad(`Promotions could not be loaded (${r.kind} ${r.status}).`);
  return { ok: true, data: r.data.items };
}
export async function createPromotionAction(input: {
  code: string; name: string; promotionType: string; startsAt: string; endsAt: string;
  percentOff: string; thresholdAmount: string; amountOff: string;
  buyQty: string; getQty: string; stackable: boolean;
}): Promise<PricingExtrasResult<Promotion>> {
  const d = await require('pricing.write'); if (d) return bad(d);
  if (!input.code.trim() || !input.name.trim()) return bad('Promotion code and name are required.');
  const nums = {
    percentOff: optNum(input.percentOff), thresholdAmount: optNum(input.thresholdAmount),
    amountOff: optNum(input.amountOff), buyQty: optNum(input.buyQty), getQty: optNum(input.getQty),
  };
  if (Object.values(nums).includes(undefined)) return bad('Promotion amounts must be numbers or empty.');
  return done(await createPromotion({
    code: input.code.trim().toUpperCase(), name: input.name.trim(),
    promotionType: input.promotionType.trim() || null,
    startsAt: input.startsAt ? new Date(input.startsAt).toISOString() : null,
    endsAt: input.endsAt ? new Date(input.endsAt).toISOString() : null,
    ...nums, ruleSkuId: null, stackable: input.stackable,
  }), 'Promotion created (activate it to go live).');
}
export async function promotionVerbAction(id: string, verb: 'activate' | 'end' | 'cancel'): Promise<PricingExtrasResult<Promotion>> {
  const d = await require('pricing.write'); if (d) return bad(d);
  return done(await promotionAction(id, verb), `Promotion ${verb === 'activate' ? 'activated' : verb === 'end' ? 'ended' : 'cancelled'}.`);
}
export async function loadPromotionSkusAction(id: string): Promise<PricingExtrasResult<PromotionSku[]>> {
  const r = await listPromotionSkus(id);
  if (!r.live || !r.data) return bad(`Promotion products could not be loaded (${r.kind} ${r.status}).`);
  return { ok: true, data: r.data.items };
}
export async function addPromotionSkuAction(input: {
  promotionId: string; skuId: string; discountType: string; value: string;
}): Promise<PricingExtrasResult<PromotionSku>> {
  const d = await require('pricing.write'); if (d) return bad(d);
  const value = Number(input.value);
  if (!input.promotionId || !input.skuId || !Number.isFinite(value))
    return bad('Promotion, product and discount value are required.');
  return done(await addPromotionSku(input.promotionId, {
    skuId: input.skuId, discountType: input.discountType || 'PERCENT', value,
  }), 'Product added to promotion.');
}
export async function loadDiscountRulesAction(): Promise<PricingExtrasResult<DiscountRule[]>> {
  const r = await listDiscountRules(1, 100);
  if (!r.live || !r.data) return bad(`Discount rules could not be loaded (${r.kind} ${r.status}).`);
  return { ok: true, data: r.data.items };
}
export async function createDiscountRuleAction(input: {
  code: string; name: string; discountType: string; value: string;
  maxDiscountAmount: string; validFrom: string; validTo: string;
}): Promise<PricingExtrasResult<DiscountRule>> {
  const d = await require('pricing.write'); if (d) return bad(d);
  const value = Number(input.value);
  const maxDiscountAmount = optNum(input.maxDiscountAmount);
  if (!input.code.trim() || !input.name.trim() || !Number.isFinite(value))
    return bad('Rule code, name and value are required.');
  if (maxDiscountAmount === undefined) return bad('Max discount must be a number or empty.');
  return done(await createDiscountRule({
    code: input.code.trim().toUpperCase(), name: input.name.trim(),
    discountType: input.discountType || 'PERCENT', value, maxDiscountAmount,
    validFrom: input.validFrom || null, validTo: input.validTo || null,
  }), 'Discount rule created (activate it to go live).');
}
export async function activateDiscountRuleAction(id: string): Promise<PricingExtrasResult<DiscountRule>> {
  const d = await require('pricing.write'); if (d) return bad(d);
  return done(await activateDiscountRule(id), 'Discount rule activated.');
}
export async function loadPendingPriceChangesAction(): Promise<PricingExtrasResult<PriceChangeRequest[]>> {
  const r = await listPendingPriceChanges(1, 100);
  if (!r.live || !r.data) return bad(`Pending price changes could not be loaded (${r.kind} ${r.status}).`);
  return { ok: true, data: r.data.items };
}
export async function requestPriceChangeAction(input: {
  skuId: string; newPrice: string; reason: string; marginCheckPassed: boolean;
}): Promise<PricingExtrasResult<PriceChangeRequest>> {
  const d = await require('pricing.write'); if (d) return bad(d);
  const newPrice = Number(input.newPrice);
  if (!input.skuId || !Number.isFinite(newPrice) || newPrice <= 0)
    return bad('Choose a product and a new price above zero.');
  return done(await requestPriceChange({
    skuId: input.skuId, newPrice, reason: input.reason.trim() || null,
    marginCheckPassed: input.marginCheckPassed,
  }), 'Price change requested — it needs approval before it applies.');
}
export async function approvePriceChangeAction(id: string, marginCheckPassed: boolean): Promise<PricingExtrasResult<PriceChangeRequest>> {
  const d = await require('pricing.write'); if (d) return bad(d);
  return done(await approvePriceChange(id, marginCheckPassed), 'Price change approved — apply it to a price list.');
}
export async function rejectPriceChangeAction(id: string): Promise<PricingExtrasResult<PriceChangeRequest>> {
  const d = await require('pricing.write'); if (d) return bad(d);
  return done(await rejectPriceChange(id), 'Price change rejected.');
}
export async function applyPriceChangeAction(id: string, priceListId: string): Promise<PricingExtrasResult<PriceChangeRequest>> {
  const d = await require('pricing.write'); if (d) return bad(d);
  if (!priceListId) return bad('Choose the price list to apply to.');
  return done(await applyPriceChange(id, priceListId), 'Price change applied to the list.');
}
export async function effectivePriceAction(skuId: string, storeId: string): Promise<
  PricingExtrasResult<{ effective: EffectivePrice; history: PriceHistory[] }>> {
  const d = await require('pricing.read'); if (d) return bad(d);
  if (!skuId) return bad('Choose a product first.');
  const [eff, hist] = await Promise.all([
    getEffectivePrice(skuId, storeId || undefined),
    listPriceHistory(skuId, 1, 20),
  ]);
  if (!eff.live || !eff.data)
    return bad(`Effective price could not be loaded (${eff.kind} ${eff.status}) — the product may have no price yet.`);
  return { ok: true, data: { effective: eff.data, history: hist.data?.items ?? [] } };
}
