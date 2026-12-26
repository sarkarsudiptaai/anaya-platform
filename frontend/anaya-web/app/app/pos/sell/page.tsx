// Sell at the till — day step 2 (route /app/pos/sell).
// Wording follows day/sell.html: "Scan or pick the goods, take the
// payment, hand over the bill."
//
// The till needs an OPEN day session: when none is open the page shows the
// open-day form inline (no separate open-day page). Live mode reads the
// session from POS. Demo figures appear ONLY on explicit opt-in
// (ANAYA_DEMO=1, S-E5.13); an unreachable server is an honest offline
// state — the durable queue/pack on the device still show — never
// demo dressed as truth.
// Stores and tills come from the store directory (config/stores.json).
import { Suspense } from 'react';
import { redirect } from 'next/navigation';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import Till from '@/components/pos/Till';
import OpenDayForm, { type StoreOption } from '@/components/pos/OpenDayForm';
import OfflineQueuePanel from '@/components/pos/OfflineQueuePanel';
import OperationsPanel from '@/components/operations/OperationsPanel';
import { getSessionUser } from '@/lib/auth';
import { getBillsToday, type TillMode } from '@/components/pos/actions';
import { getCurrentUserId, getOpenSession } from '@/lib/pos-api';
import { getStoreDirectory } from '@/lib/store-directory';
import { getDemoSession } from '@/components/pos/demo-store';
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
  const directory = getStoreDirectory();
  const authSession = await getSessionUser();
  const stores = await directory.getStores();
  const tills = (
    await Promise.all(stores.map((s) => directory.getTills(s.id)))
  ).flat();
  const storeOptions: StoreOption[] = stores.map((s) => ({
    id: s.id,
    code: s.code,
    name: s.name,
    tills: tills
      .filter((t) => t.storeId === s.id)
      .map((t) => ({ id: t.id, code: t.code, label: t.label })),
  }));
  const sessionResult = await getOpenSession(tills.map((t) => t.id));
  // Live/demo discrimination (S-E5.13): demo only on explicit opt-in.
  // Expired sign-in goes to login (after one refresh attempt in the
  // gateway client); forbidden/server errors are honest states.
  if (sessionResult.kind === 'unauthenticated') redirect('/login');
  if (!sessionResult.live && sessionResult.kind !== 'unreachable') {
    return (
      <div>
        <PageHeader
          eyebrow="Today"
          title="Sell at the till"
          subtitle="Scan or pick the goods, take the payment, hand over the bill."
        />
        <div
          role="alert"
          className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200"
        >
          {sessionResult.kind === 'forbidden'
            ? 'You do not have permission to use the till. Ask an administrator.'
            : `The till service answered ${sessionResult.status}. Try again, or ask for help if it stays.`}
        </div>
      </div>
    );
  }
  if (!sessionResult.live && !config.demoOptIn) {
    // Unreachable, no demo opt-in: honest offline state. The queue
    // panel still renders from IndexedDB so queued documents, pack
    // state and enrolment are visible; selling needs the open day
    // session from the server or a previously loaded till.
    return (
      <div>
        <PageHeader
          eyebrow="Today"
          title="Sell at the till"
          subtitle="Scan or pick the goods, take the payment, hand over the bill."
        />
        <div
          role="alert"
          className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200"
        >
          The server is unreachable. This is not demo data and no figures
          are shown. Queued offline documents on this device are safe
          below and will sync with an acknowledgement when the connection
          returns. Reconnect to open the day / load the till.
        </div>
        <OfflineQueuePanel currentUser="offline" />
      </div>
    );
  }
  const mode: TillMode = sessionResult.live ? 'live' : 'demo';
  const session = sessionResult.live
    ? sessionResult.session
    : getDemoSession();
  const bills = await getBillsToday(mode);
  const userId = mode === 'live' ? await getCurrentUserId() : null;
  const currentUser = userId ?? DEMO.user.name;
  const storeLabel =
    stores.find((s) => s.id === session?.storeId)?.name ?? DEMO.store.name;
  const tillLabel =
    tills.find((t) => t.id === session?.tillId)?.label ?? 'Till 1';

  return (
    <div>
      {mode === 'demo' && <DemoBadge />}
      <PageHeader
        eyebrow={`Today · ${storeLabel}`}
        title="Sell at the till"
        subtitle="Scan or pick the goods, take the payment, hand over the bill."
      />
      {session === null ? (
        <OpenDayForm mode={mode} stores={storeOptions} />
      ) : (
        <Till
          mode={mode}
          session={session}
          billsToday={bills}
          currentUser={currentUser}
          storeLabel={storeLabel}
          tillLabel={tillLabel}
        />
      )}
      {mode === 'live' ? (
        <div className="mt-4">
          <OfflineQueuePanel
            currentUser={currentUser}
            storeId={session?.storeId}
            tillId={session?.tillId}
            daySessionId={session?.id ?? null}
          />
        </div>
      ) : null}
      {mode === 'live' && (
        <div className="mt-6"><OperationsPanel area="pos" permissions={authSession?.permissions ?? []} /></div>
      )}
    </div>
  );
}
