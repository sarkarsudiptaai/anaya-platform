import { Suspense } from 'react';
import { io } from 'next/cache';
import Dashlet from '@/components/ui/Dashlet';
import KpiCard from '@/components/ui/KpiCard';
import PageHeader from '@/components/ui/PageHeader';
import StatusPill from '@/components/ui/StatusPill';
import PeriodSwitch from '@/components/dashboards/PeriodSwitch';
import {
  DashboardBanners, NotWiredYet, TopSellers, cardFace, type SkuBalance,
} from '@/components/dashboards/shared';
import { getPosDaySessions, getSkus, getStockBalances } from '@/lib/api';
import { DEMO } from '@/lib/demo-data';
import { cardStateOf, rollupCardState } from '@/lib/dashboard-state';

async function skuBalance(name: string): Promise<SkuBalance> {
  const found = await getSkus(name, 1, 20);
  if (!found.live) return { state: cardStateOf(found), status: found.status, balance: null };
  const sku = (found.data?.items ?? []).find((s) =>
    s.name.toLowerCase().includes(name.toLowerCase()));
  if (!sku) return { state: 'live', status: 200, balance: null };
  const balances = await getStockBalances(undefined, sku.id);
  if (!balances.live)
    return { state: cardStateOf(balances), status: balances.status, balance: null };
  return { state: 'live', status: 200, balance: balances.data?.items[0] ?? null };
}

/** Store Manager dashboard — per-card live/demo; 403/5xx honest per card. */
export default function ManagerDashboardPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading today&apos;s figures…</p>}>
      <ManagerDashboardContent />
    </Suspense>
  );
}

async function ManagerDashboardContent() {
  await io();
  const [sessions, toorDal, colgate] = await Promise.all([
    getPosDaySessions(), skuBalance('Toor Dal'), skuBalance('Colgate'),
  ]);
  const sessionsState = cardStateOf(sessions);
  const rollup = rollupCardState([sessionsState, toorDal.state, colgate.state]);
  const openSession = sessions.live
    ? (sessions.data?.items.find((s) => s.status === 'OPEN') ?? null) : null;

  const day = (
    <>
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiCard label="Till" {...cardFace(
          sessionsState, sessions.status,
          { value: openSession ? 'Open' : 'Closed',
            sub: openSession
              ? `till ${openSession.tillId.slice(0, 8)} · opened`
              : 'open it to start selling' },
          { value: 'Closed', sub: 'open it to start selling' },
        )} />
        <KpiCard label="Toor Dal left" {...cardFace(
          toorDal.state, toorDal.status,
          { value: toorDal.balance ? String(toorDal.balance.availableQty) : '—',
            sub: toorDal.balance ? 'available to sell' : 'not in stock at this store' },
          { value: String(DEMO.lowStock[0].qty),
            trend: { direction: 'down', text: 'low — order more' } },
        )} />
        <KpiCard label="Colgate in stock" {...cardFace(
          colgate.state, colgate.status,
          { value: colgate.balance ? String(colgate.balance.physicalQty) : '—',
            sub: colgate.balance
              ? `${colgate.balance.availableQty} available to sell`
              : 'not in stock at this store' },
          { value: String(DEMO.atpColgate.physical),
            sub: `${DEMO.atpColgate.available} available to sell` },
        )} />
        <KpiCard label="Deliveries today" {...cardFace(
          rollup, 0,
          { value: '—', sub: 'deliveries feed not wired yet' },
          { value: '1', sub: 'from Anaya Wholesale' },
        )} />
      </div>
      <div className="mt-4 grid grid-cols-1 gap-3 lg:grid-cols-2">
        <Dashlet title="Your work">
          <ul className="list-disc space-y-1 pl-5 text-sm text-slate-300">
            <li>Open the day</li>
            <li>Your tills — open, sell, close, and what to do if the internet goes down.</li>
            <li>Check stock — what is low, what to order.</li>
            <li>Stock reports — what ran out, what is getting old.</li>
            <li>Receive stock — check the delivery when it arrives.</li>
            <li>Close the day — count the cash, see the day&apos;s sales.</li>
          </ul>
        </Dashlet>
        {rollup === 'demo' ? (
          <Dashlet title="What needs you (demo)">
            <div className="flex items-start justify-between gap-3 border-b border-slate-800 py-2 text-sm last:border-0">
              <div>
                <div><b>Stock — Toor Dal is low</b></div>
                <div className="text-slate-400">6 left at Main Road — order 20 from Anaya Wholesale</div>
              </div>
              <StatusPill tone="amber">needs you</StatusPill>
            </div>
            <div className="flex items-start justify-between gap-3 border-b border-slate-800 py-2 text-sm last:border-0">
              <div>
                <div><b>Till 1 price changed at a till</b></div>
                <div className="text-slate-400">A cashier changed a price — the manager has checked it</div>
              </div>
              <StatusPill tone="green">approved</StatusPill>
            </div>
          </Dashlet>
        ) : (
          <Dashlet title="What needs you">
            <p className="text-sm text-slate-400">
              {rollup === 'live'
                ? 'The live approvals feed is not wired yet — low-stock and till exceptions arrive through Inventory and POS.'
                : 'Approvals unavailable right now — no demo items are shown instead.'}
            </p>
          </Dashlet>
        )}
      </div>
      <div className="mt-4 rounded-lg border border-teal-500/60 bg-slate-900 px-4 py-3">
        <h2 className="text-base font-semibold text-slate-50">What do I do next?</h2>
        <p className="mt-1 text-sm text-slate-300">
          {sessionsState === 'live' && !openSession
            ? 'Open the day.'
            : sessionsState === 'live'
              ? 'Check stock and the tills.'
              : 'Check the till session.'}
        </p>
      </div>
    </>
  );

  const week = rollup === 'demo'
    ? <div className="grid grid-cols-1 gap-3 lg:grid-cols-2"><TopSellers state={rollup} /></div>
    : <NotWiredYet title="This week" state={rollup} />;
  const month = rollup === 'demo' ? (
    <div className="grid grid-cols-1 gap-3 lg:grid-cols-2">
      <TopSellers state={rollup} />
      <Dashlet title="This month">
        <p className="text-sm text-slate-400">
          Monthly totals are not part of the demo figures — the day and week
          views carry what is established.
        </p>
      </Dashlet>
    </div>
  ) : <NotWiredYet title="This month" state={rollup} />;

  return (
    <div>
      <DashboardBanners states={[sessionsState, toorDal.state, colgate.state]} />
      <PageHeader eyebrow="Today" title="Your shop today — Store manager"
        subtitle="Open the day, count the cash, and check what is low." />
      <PeriodSwitch day={day} week={week} month={month} />
    </div>
  );
}
