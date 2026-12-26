// Handle a return — the day's third job. Wording follows
// anaya-user-journey-clean/day/return.html: be kind, be quick, and keep
// the goods aside until they are checked.
//
// The page itself reads nothing at render time beyond one cheap liveness
// probe (any HTTP answer counts as reachable), so it renders on every
// request with the shell static and the flow streaming in. The whole
// return flow is interactive and lives in the client component below.
import { Suspense } from 'react';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import ReturnFlow from '@/components/returns/ReturnFlow';
import { getOpenReturns, getReturnsHistory, probeReturnsBackend } from '@/lib/returns-api';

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

export default function ReturnPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading…</p>}>
      <ReturnPageContent />
    </Suspense>
  );
}

async function ReturnPageContent() {
  await io();
  const reachable = await probeReturnsBackend();
  const openReturns = reachable ? await getOpenReturns() : [];
  const history = reachable ? await getReturnsHistory() : [];
  return (
    <div>
      <PageHeader
        eyebrow="Today · Main Road Store"
        title="Handle a return"
        subtitle="A customer brings goods back. Be kind, be quick, and keep the goods aside until they are checked."
      />
      {!reachable ? <DemoBadge /> : null}
      <ReturnFlow backendReachable={reachable} openReturns={openReturns} history={history} />
    </div>
  );
}
