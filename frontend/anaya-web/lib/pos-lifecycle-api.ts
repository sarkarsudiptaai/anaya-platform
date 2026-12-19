// Server-only typed client for Slice 6 POS lifecycle (shift, hold/recall,
// drawer cash movements, X/Z, receipt, invoice gaps) through the Gateway.
// Never throws on network failure; errors surface honestly.
import 'server-only';

import { gatewayFetch } from './gateway';
import type { Sale } from './api';

export type LifecycleResult<T> = {
  ok: boolean;
  status: number;
  data: T | null;
  error?: string;
};

export type Shift = {
  id: string;
  daySessionId: string;
  cashierId: string;
  status: string;
  openingFloat: number;
  handoverCount: number | null;
  salesTotal: number;
  salesCount: number;
};

export type CashMovement = {
  id: string;
  movementType: string;
  amount: number;
  signedAmount: number;
  reason: string;
};

export type DayReport = {
  daySessionId: string;
  kind: string;
  zNumber: number | null;
  snapshot: string;
  printCount: number;
  isDuplicate: boolean;
};

async function call<T>(
  path: string,
  init?: RequestInit,
): Promise<LifecycleResult<T>> {
  let res: Response;
  try {
    res = await gatewayFetch(path, init);
  } catch {
    return { ok: false, status: 0, data: null, error: 'Could not reach the Anaya services.' };
  }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const body = (await res.json()) as { detail?: unknown };
      if (typeof body.detail === 'string') detail = body.detail;
    } catch {
      // fall through to status message
    }
    return {
      ok: false,
      status: res.status,
      data: null,
      error: detail ?? `The services answered ${res.status}.`,
    };
  }
  const data = (await res.json().catch(() => null)) as T | null;
  return { ok: true, status: res.status, data };
}

function post<T>(path: string, body: unknown): Promise<LifecycleResult<T>> {
  return call<T>(path, { method: 'POST', body: JSON.stringify(body) });
}

export function openShift(daySessionId: string, openingFloat: number) {
  return post<Shift>('/pos/api/lifecycle/shifts', { daySessionId, openingFloat });
}

export function closeShift(shiftId: string, handoverCount: number | null, note: string | null) {
  return post<Shift>(`/pos/api/lifecycle/shifts/${shiftId}/close`, { handoverCount, note });
}

export function holdSale(saleId: string, reason: string, recallCode: string) {
  return post<Sale>(`/pos/api/sales/${saleId}/hold`, { reason, recallCode });
}

export function recallSale(saleId: string, recallCode: string, targetDaySessionId: string | null) {
  return post<Sale>(`/pos/api/sales/${saleId}/recall`, { recallCode, targetDaySessionId });
}

export function listHeldSales(storeId: string) {
  return call<Sale[]>(`/pos/api/lifecycle/held-sales?storeId=${storeId}`);
}

export function recordCashMovement(input: {
  daySessionId: string;
  movementType: string;
  amount: number;
  reason: string;
  reference?: string | null;
}) {
  return post<CashMovement>('/pos/api/lifecycle/cash-movements', {
    ...input,
    reference: input.reference ?? null,
  });
}

export function noSaleDrawerOpen(daySessionId: string, reason: string) {
  return post<CashMovement>('/pos/api/lifecycle/no-sale', { daySessionId, reason });
}

export function getXReport(daySessionId: string) {
  return call<DayReport>(`/pos/api/lifecycle/day-sessions/${daySessionId}/x-report`);
}

export function getZReport(daySessionId: string) {
  return call<DayReport>(`/pos/api/lifecycle/day-sessions/${daySessionId}/z-report`);
}

export function applyBillDiscount(saleId: string, amount: number, reasonCode: string) {
  return post<Sale>(`/pos/api/sales/${saleId}/bill-discount`, { amount, reasonCode });
}

export function applyPromotion(saleId: string, promotionCode: string) {
  return post<Sale>(`/pos/api/sales/${saleId}/promotion`, { promotionCode });
}

/** Denomination blind-count total (S-E5.6): counts by denomination. */
export function denominationTotal(counts: Record<string, number>): number {
  return Object.entries(counts).reduce(
    (sum, [denomination, count]) => sum + Number(denomination) * count,
    0,
  );
}
