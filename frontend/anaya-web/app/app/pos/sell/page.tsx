// Sell at the till — day step 2 (route /app/pos/sell).
// Wording follows day/sell.html: "Scan or pick the goods, take the
// payment, hand over the bill."
//
// The till needs an OPEN day session: when none is open the page shows the
// open-day form inline (no separate open-day page). Live mode reads the
// session from POS; when the gateway is unreachable the page runs the
// whole flow in memory with the demo figures and a visible badge.
import { Suspense } from 'react';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import Till from '@/components/pos/Till';
import OpenDayForm from '@/components/pos/OpenDayForm';
import { getBillsToday, type TillMode } from '@/components/pos/actions';
import { getCurrentUserId, getOpenSession } from '@/lib/pos-api';
import { getDemoSession } from '@/components/pos/demo-store';
import { DEMO } from '@/lib/demo-data';

function DemoBadge() {
  return (
    <div
      role="status"
      className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300"
    >
      Demo data — backend unreachable
    </div>
  );
}

export default function SellPage() {
  return (
    <Suspense
      fallback={<p className="text-sm text-slate-400">Loading the till…</p>}
    >
      <SellContent />
    </Suspense>
  );
}

// Till data is request-time — await io() before fetching, so this renders
// on every request instead of prerendering against a dead gateway.
async function SellContent() {
  await io();
  const sessionResult = await getOpenSession();
  const mode: TillMode = sessionResult.live ? 'live' : 'demo';
  const session = sessionResult.live
    ? sessionResult.session
    : getDemoSession();
  const bills = await getBillsToday(mode);
  const userId = mode === 'live' ? await getCurrentUserId() : null;
  const currentUser = userId ?? DEMO.user.name;

  return (
    <div>
      {mode === 'demo' && <DemoBadge />}
      <PageHeader
        eyebrow="Today · Main Road Store"
        title="Sell at the till"
        subtitle="Scan or pick the goods, take the payment, hand over the bill."
      />
      {session === null ? (
        <OpenDayForm mode={mode} />
      ) : (
        <Till
          mode={mode}
          session={session}
          billsToday={bills}
          currentUser={currentUser}
        />
      )}
    </div>
  );
}
