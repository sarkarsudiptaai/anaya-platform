// Close the day — day step 6 (route /app/pos/close-day). Completes the
// day loop: open (Sell) → sell → return → close.
//
// The page loads the OPEN day session plus the day's trading. If no day is
// open it says so plainly with a link to Sell — it never opens a session
// from here. Demo ONLY on explicit opt-in when unreachable, like Sell;
// 401 → login, 403/5xx honest, unreachable w/o opt-in offline.
import { Suspense } from 'react';
import { redirect } from 'next/navigation';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import EmptyState from '@/components/ui/EmptyState';
import CloseDay from '@/components/pos/CloseDay';
import {
  closeDaySession,
  closeDemoSession,
  getDaySummary,
  summariseDay,
  todaySessionSales,
  type CloseMode,
  type CloseResult,
  type DaySummary,
  type SaleWithPayments,
} from '@/lib/pos-close-api';
import { getStoreDirectory } from '@/lib/store-directory';
import {
  getDemoSaleState,
  getDemoSession,
  getDemoTodaySales,
} from '@/components/pos/demo-store';
import { DEMO } from '@/lib/demo-data';
import { config } from '@/lib/config';

function DemoBadge() {
  return (
    <div
      role="status"
      className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300"
    >
      DEMO DATA — explicit demo mode (ANAYA_DEMO=1), not your shop
    </div>
  );
}

async function closeDayAction(
  mode: CloseMode,
  sessionId: string,
  closingCash: number,
  expectedCash: number,
  override?: {
    forceCloseReason: string;
    approverToken: string;
    denominations?: string | null;
    varianceReason?: string | null;
  },
): Promise<CloseResult> {
  'use server';
  if (mode === 'demo') {
    const demoSession = getDemoSession();
    if (demoSession === null || demoSession.id !== sessionId) {
      return {
        ok: false,
        status: 404,
        session: null,
        error: 'Demo day session not found — open the day in Sell first.',
      };
    }
    return closeDemoSession(demoSession, closingCash, expectedCash);
  }
  return closeDaySession(sessionId, closingCash, override);
}

export default function CloseDayPage() {
  return (
    <Suspense
      fallback={<p className="text-sm text-slate-400">Loading the day…</p>}
    >
      <CloseDayContent />
    </Suspense>
  );
}

// Day data is request-time — await io() before fetching, so this renders
// on every request instead of prerendering against a dead gateway.
async function CloseDayContent() {
  await io();
  const directory = getStoreDirectory();
  const stores = await directory.getStores();
  const tills = (
    await Promise.all(stores.map((s) => directory.getTills(s.id)))
  ).flat();
  const result = await getDaySummary(tills.map((t) => t.id));
  if (result.kind === 'unauthenticated') redirect('/login');
  if (!result.live && result.kind !== 'unreachable') {
    return (<div><PageHeader eyebrow="Today" title="Close the day"
      subtitle="Count the cash, check it against the day's bills, and close the till." />
      <div role="alert" className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
        {result.kind === 'forbidden'
          ? 'You do not have permission to close the day. Ask an administrator.'
          : `The till service answered ${result.status}. No demo figures are shown. Try again, or ask for help if it stays.`}
      </div></div>);
  }
  if (!result.live && !config.demoOptIn) {
    return (<div><PageHeader eyebrow="Today" title="Close the day"
      subtitle="Count the cash, check it against the day's bills, and close the till." />
      <div role="alert" className="rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200">
        The server is unreachable. This is not demo data and no figures
        are shown. Reconnect to close the day — do not close against
        invented numbers.
      </div></div>);
  }
  const mode: CloseMode = result.live ? 'live' : 'demo';
  // Demo mode: the in-memory demo session and its sales, same rules as
  // live — the demo day is whatever was sold in the demo till.
  const demoSummary: DaySummary | null =
    mode === 'demo'
      ? (() => {
          const demoSession = getDemoSession();
          if (demoSession === null) return null;
          const sales = todaySessionSales(
            demoSession.id,
            getDemoTodaySales(),
          );
          const withPayments: SaleWithPayments[] = sales.map((sale) => ({
            sale,
            payments: (getDemoSaleState(sale.id)?.payments ?? []).map(
              (p) => ({
                method: p.method,
                amount: p.amount,
                status: p.status,
              }),
            ),
          }));
          return summariseDay(demoSession, withPayments);
        })()
      : null;
  const summary = result.summary ?? demoSummary;
  const storeLabel = summary
    ? (stores.find((s) => s.id === summary.session.storeId)?.name ??
      DEMO.store.name)
    : DEMO.store.name;
  const tillLabel = summary
    ? (tills.find((t) => t.id === summary.session.tillId)?.label ?? 'Till 1')
    : 'Till 1';

  return (
    <div>
      {mode === 'demo' && <DemoBadge />}
      <PageHeader
        eyebrow={`Today · ${storeLabel}`}
        title="Close the day"
        subtitle="Count the cash, check it against the day's bills, and close the till."
      />
      {summary === null ? (
        <EmptyState
          title="No day is open"
          description="There is no open day session for this till. Open the day in Sell first, then come back here to close it."
          action={{ label: 'Open the day in Sell', href: '/app/pos/sell' }}
        />
      ) : (
        <CloseDay
          mode={mode}
          summary={summary}
          storeLabel={storeLabel}
          tillLabel={tillLabel}
          closeDay={closeDayAction}
        />
      )}
    </div>
  );
}
