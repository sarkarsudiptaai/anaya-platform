// Server-only typed client for closing the day (POS 5008, day step 6).
// Every function returns a result object and NEVER throws on network
// failure. The close itself is a POST; the service computes expected cash
// and variance — the till's own computed figures are shown before closing,
// and the service's figures are the ones that count.
//
// Response shapes are copied from the backend DTOs — see POS_EXIT_CHECK.md
// §3 step 12 (close: POST /pos/api/day-sessions/{id}/close {closingCash}
// → 200 CLOSED with expectedCash + variance; closing again → 400).
//
// This module never imports the demo store: the demo store uses the `@/`
// alias, which vitest cannot resolve. Demo data reaches this module as
// plain arguments (the page imports the demo store, Next resolves `@/`).
import 'server-only';

import { gatewayFetch } from './gateway';
import {
  getAllTodaySales,
  todayPeriod,
  type DaySession,
  type Sale,
} from './api';
import { getOpenSession, getSalePayments } from './pos-api';

export type CloseMode = 'live' | 'demo';

/** The day's trading, as the till sees it before closing. */
export type DaySummary = {
  session: DaySession;
  /** COMPLETED bills today. */
  billsToday: number;
  completedCount: number;
  voidedCount: number;
  /** Sum of COMPLETED grand totals. */
  salesTotal: number;
  /** Authorised/captured payments on COMPLETED sales, by method. */
  paymentMix: Record<string, number>;
  /** Cash actually held from today's sales (capped per sale at its grand total). */
  cashTaken: number;
  /** Opening cash + cash taken — the till's own figure; the service's is the one that counts. */
  expectedCash: number;
};

export type DaySummaryResult = { live: boolean; status: number; kind: import('./session').GatewayKind; summary: DaySummary | null };

export type CloseResult = {
  ok: boolean;
  status: number;
  session: DaySession | null;
  /** Plain-language error for the UI; absent when ok. */
  error?: string;
};

export type SaleWithPayments = {
  sale: Sale;
  payments: { method: string; amount: number; status: string }[];
};

/** A payment counts towards the day only while AUTHORISED or CAPTURED. */
function counts(payment: { status: string }): boolean {
  return payment.status === 'AUTHORISED' || payment.status === 'CAPTURED';
}

/**
 * Pure summary: opening cash + cash taken on COMPLETED sales, capped per
 * sale at its grand total (the ₹400 cash payment on a ₹330 bill counts as
 * ₹330 — the excess is change given back, not cash held). UPI/card count
 * for nothing at close. VOIDED sales are excluded entirely.
 */
export function summariseDay(
  session: DaySession,
  sales: SaleWithPayments[],
): DaySummary {
  const completed = sales.filter((s) => s.sale.status === 'COMPLETED');
  const voided = sales.filter((s) => s.sale.status === 'VOIDED');
  const paymentMix: Record<string, number> = {};
  let cashTaken = 0;
  for (const { sale, payments } of completed) {
    let cashForSale = 0;
    for (const p of payments) {
      if (!counts(p)) continue;
      paymentMix[p.method] = (paymentMix[p.method] ?? 0) + p.amount;
      if (p.method === 'CASH') cashForSale += p.amount;
    }
    cashTaken += Math.min(cashForSale, sale.grandTotal);
  }
  return {
    session,
    billsToday: completed.length,
    completedCount: completed.length,
    voidedCount: voided.length,
    salesTotal: completed.reduce((sum, s) => sum + s.sale.grandTotal, 0),
    paymentMix,
    cashTaken,
    expectedCash: session.openingCash + cashTaken,
  };
}

/**
 * Today's bills for one session — COMPLETED or VOIDED, created on the
 * store's day in Asia/Kolkata. The page uses it to build the demo summary
 * from the in-memory demo sales.
 */
export function todaySessionSales(
  sessionId: string,
  sales: Sale[],
): Sale[] {
  const today = todayPeriod();
  return sales.filter(
    (s) =>
      s.daySessionId === sessionId &&
      todayPeriod(new Date(s.createdAt)) === today &&
      (s.status === 'COMPLETED' || s.status === 'VOIDED'),
  );
}

function closeError(status: number, detail?: string): string {
  if (status === 0) return 'Could not reach the Anaya services.';
  if (detail) return detail;
  switch (status) {
    case 400:
      return 'The day is already closed — or the closing cash was refused. Check and try again.';
    case 401:
      return 'Your sign-in has expired — log in again.';
    case 403:
      return 'You do not have permission to close the day.';
    case 404:
      return 'Day session not found — it may have been closed elsewhere.';
    default:
      return `The services answered ${status}.`;
  }
}

/**
 * Load the OPEN day session for the tills plus the day's trading, live
 * from POS. Live false means the gateway did not answer — the page then
 * falls back to the demo session. Summary null means no day is open.
 */
export async function getDaySummary(
  tillIds: string[],
): Promise<DaySummaryResult> {
  const open = await getOpenSession(tillIds);
  if (!open.live) return { live: false, status: open.status, kind: open.kind, summary: null };
  if (open.session === null) return { live: true, status: 200, kind: 'live', summary: null };
  const session = open.session;
  const salesResult = await getAllTodaySales();
  if (!salesResult.live || salesResult.data === null) {
    return { live: false, status: salesResult.status, kind: salesResult.kind, summary: null };
  }
  const sessionSales = todaySessionSales(session.id, salesResult.data);
  const completed = sessionSales.filter((s) => s.status === 'COMPLETED');
  const paymentResults = await Promise.all(
    completed.map((s) => getSalePayments(s.id)),
  );
  const failedPayment = paymentResults.find((r) => !r.live || r.data === null);
  if (failedPayment) {
    return { live: false, status: failedPayment.status, kind: failedPayment.kind, summary: null };
  }
  const paymentsBySale = new Map(
    completed.map((sale, i) => [
      sale.id,
      (paymentResults[i].data?.items ?? []).map((p) => ({
        method: p.method,
        amount: p.amount,
        status: p.status,
      })),
    ]),
  );
  const withPayments: SaleWithPayments[] = sessionSales.map((sale) => ({
    sale,
    payments: paymentsBySale.get(sale.id) ?? [],
  }));
  return { live: true, status: 200, kind: 'live', summary: summariseDay(session, withPayments) };
}

/**
 * Close the day, live: POST /pos/api/day-sessions/{id}/close
 * {closingCash}. The service computes expected cash and variance; the
 * response session carries them. Closing an already-closed session is a
 * 400 — surfaced honestly, never faked.
 */
export async function closeDaySession(
  sessionId: string,
  closingCash: number,
  override?: {
    forceCloseReason: string;
    approverToken: string;
    denominations?: string | null;
    varianceReason?: string | null;
  },
): Promise<CloseResult> {
  if (!Number.isFinite(closingCash) || closingCash < 0) {
    return {
      ok: false,
      status: 0,
      session: null,
      error: 'Closing cash must be zero or more.',
    };
  }
  let res: Response;
  try {
    res = await gatewayFetch(`/pos/api/day-sessions/${sessionId}/close`, {
      method: 'POST',
      headers: override
        ? { 'X-Approver-Authorization': `Bearer ${override.approverToken}` }
        : undefined,
      body: JSON.stringify({
        closingCash,
        forceCloseReason: override?.forceCloseReason || null,
        denominations: override?.denominations ?? null,
        varianceReason: override?.varianceReason ?? null,
      }),
    });
  } catch {
    return { ok: false, status: 0, session: null, error: closeError(0) };
  }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const body = (await res.json()) as {
        detail?: unknown;
        title?: unknown;
      };
      if (typeof body.detail === 'string') detail = body.detail;
      else if (typeof body.title === 'string') detail = body.title;
    } catch {
      // No JSON error body — fall back to the status message.
    }
    return {
      ok: false,
      status: res.status,
      session: null,
      error: closeError(res.status, detail),
    };
  }
  const session = (await res.json()) as DaySession;
  return { ok: true, status: res.status, session };
}

/**
 * Close the day in demo mode: marks the passed in-memory demo session
 * CLOSED in place (same process, resets on restart), so Sell shows the
 * day as closed afterwards. Variance is closing minus the till's own
 * expected cash — the figure the page computed for the summary.
 */
export function closeDemoSession(
  session: DaySession,
  closingCash: number,
  expectedCash: number,
): CloseResult {
  if (!Number.isFinite(closingCash) || closingCash < 0) {
    return {
      ok: false,
      status: 0,
      session: null,
      error: 'Closing cash must be zero or more.',
    };
  }
  if (session.status !== 'OPEN') {
    return {
      ok: false,
      status: 400,
      session: null,
      error: 'This day is already closed.',
    };
  }
  const now = new Date().toISOString();
  session.status = 'CLOSED';
  session.closedAt = now;
  session.closingCash = closingCash;
  session.expectedCash = expectedCash;
  session.variance = closingCash - expectedCash;
  session.updatedAt = now;
  session.version += 1;
  return { ok: true, status: 200, session };
}
