import { Suspense } from 'react';
import { io } from 'next/cache';

import Dashlet from '@/components/ui/Dashlet';
import KpiCard from '@/components/ui/KpiCard';
import PageHeader from '@/components/ui/PageHeader';
import StatusPill from '@/components/ui/StatusPill';
import PeriodSwitch from '@/components/dashboards/PeriodSwitch';
import {
  getPosDaySessions,
  getSkus,
  getStockBalances,
  type StockBalance,
} from '@/lib/api';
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

type SkuBalance = { live: boolean; balance: StockBalance | null };

/** Find a SKU by name search, then its stock balance. live=false only when a call fails. */
async function skuBalance(name: string): Promise<SkuBalance> {
  const found = await getSkus(name, 1, 20);
  if (!found.live) return { live: false, balance: null };
  const sku = (found.data?.items ?? []).find((s) =>
    s.name.toLowerCase().includes(name.toLowerCase()),
  );
  if (!sku) return { live: true, balance: null };
  const balances = await getStockBalances(undefined, sku.id);
  if (!balances.live) return { live: false, balance: null };
  return { live: true, balance: balances.data?.items[0] ?? null };
}

function TopSellers() {
  return (
    <Dashlet title="What sold this week">
      {DEMO.weeklyTopSellers.map((row) => (
        <div
          key={row.sku}
          className="flex items-center justify-between border-b border-slate-800 py-2 text-sm last:border-0"
        >
          <span>{row.sku}</span>
          <span className="font-semibold">{row.qty} sold</span>
        </div>
      ))}
    </Dashlet>
  );
}

function NotWiredYet({ title }: { title: string }) {
  return (
    <Dashlet title={title}>
      <p className="text-sm text-slate-400">
        Not wired to live data yet — the Reporting service records daily KPI
        values (K01); weekly and monthly rollups are a later step.
      </p>
    </Dashlet>
  );
}

/**
 * Store Manager dashboard — "Your shop today". Content and wording from
 * anaya-user-journey-clean/entry/dashboard-manager.html.
 * Live: day sessions (till status) + stock balances for Toor Dal and
 * Colgate (by name search, as in the Catalog exit check). Deliveries have
 * no live source in scope for v1.
 */
export default function ManagerDashboardPage() {
  return (
    <Suspense
      fallback={
        <p className="text-sm text-slate-400">Loading today&apos;s figures…</p>
      }
    >
      <ManagerDashboardContent />
    </Suspense>
  );
}

// Live data is request-time — await io() before fetching, so this renders
// on every request instead of prerendering against a dead gateway.
async function ManagerDashboardContent() {
  await io();
  const [sessions, toorDal, colgate] = await Promise.all([
    getPosDaySessions(),
    skuBalance('Toor Dal'),
    skuBalance('Colgate'),
  ]);
  const live = sessions.live && toorDal.live && colgate.live;
  const openSession = live
    ? (sessions.data?.items.find((s) => s.status === 'OPEN') ?? null)
    : null;

  const day = (
    <>
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiCard
          label="Till"
          value={live ? (openSession ? 'Open' : 'Closed') : 'Closed'}
          sub={
            live
              ? openSession
                ? `till ${openSession.tillId.slice(0, 8)} · opened`
                : 'open it to start selling'
              : 'open it to start selling'
          }
        />
        <KpiCard
          label="Toor Dal left"
          value={
            live
              ? toorDal.balance
                ? String(toorDal.balance.availableQty)
                : '—'
              : String(DEMO.lowStock[0].qty)
          }
          trend={
            live
              ? undefined
              : { direction: 'down', text: 'low — order more' }
          }
          sub={
            live
              ? toorDal.balance
                ? 'available to sell'
                : 'not in stock at this store'
              : undefined
          }
        />
        <KpiCard
          label="Colgate in stock"
          value={
            live
              ? colgate.balance
                ? String(colgate.balance.physicalQty)
                : '—'
              : String(DEMO.atpColgate.physical)
          }
          sub={
            live
              ? colgate.balance
                ? `${colgate.balance.availableQty} available to sell`
                : 'not in stock at this store'
              : `${DEMO.atpColgate.available} available to sell`
          }
        />
        <KpiCard
          label="Deliveries today"
          value={live ? '—' : '1'}
          sub={
            live ? 'deliveries feed not wired yet' : 'from Anaya Wholesale'
          }
        />
      </div>
      <div className="mt-4 grid grid-cols-1 gap-3 lg:grid-cols-2">
        <Dashlet title="Your work">
          <ul className="list-disc space-y-1 pl-5 text-sm text-slate-300">
            <li>Open the day</li>
            <li>
              Your tills — open, sell, close, and what to do if the internet
              goes down.
            </li>
            <li>Check stock — what is low, what to order.</li>
            <li>Stock reports — what ran out, what is getting old.</li>
            <li>Receive stock — check the delivery when it arrives.</li>
            <li>Close the day — count the cash, see the day&apos;s sales.</li>
          </ul>
        </Dashlet>
        {live ? (
          <Dashlet title="What needs you">
            <p className="text-sm text-slate-400">
              The live approvals feed is not wired yet — low-stock and till
              exceptions arrive through Inventory and POS, and no list
              endpoint is in scope for v1.
            </p>
          </Dashlet>
        ) : (
          <Dashlet title="What needs you">
            <div className="flex items-start justify-between gap-3 border-b border-slate-800 py-2 text-sm last:border-0">
              <div>
                <div>
                  <b>Stock — Toor Dal is low</b>
                </div>
                <div className="text-slate-400">
                  6 left at Main Road — order 20 from Anaya Wholesale
                </div>
              </div>
              <StatusPill tone="amber">needs you</StatusPill>
            </div>
            <div className="flex items-start justify-between gap-3 border-b border-slate-800 py-2 text-sm last:border-0">
              <div>
                <div>
                  <b>Till 1 price changed at a till</b>
                </div>
                <div className="text-slate-400">
                  A cashier changed a price — the manager has checked it
                </div>
              </div>
              <StatusPill tone="green">approved</StatusPill>
            </div>
          </Dashlet>
        )}
      </div>
      <div className="mt-4 rounded-lg border border-teal-500/60 bg-slate-900 px-4 py-3">
        <h2 className="text-base font-semibold text-slate-50">
          What do I do next?
        </h2>
        <p className="mt-1 text-sm text-slate-300">Open the day.</p>
        <p className="mt-1 text-sm text-slate-400">
          Staff today: cashier on Till 1, stock keeper in the back room.
        </p>
      </div>
    </>
  );

  const week = live ? (
    <NotWiredYet title="This week" />
  ) : (
    <div className="grid grid-cols-1 gap-3 lg:grid-cols-2">
      <TopSellers />
    </div>
  );

  const month = live ? (
    <NotWiredYet title="This month" />
  ) : (
    <div className="grid grid-cols-1 gap-3 lg:grid-cols-2">
      <TopSellers />
      <Dashlet title="This month">
        <p className="text-sm text-slate-400">
          Monthly totals are not part of the demo figures — the day and week
          views carry what is established.
        </p>
      </Dashlet>
    </div>
  );

  return (
    <div>
      {!live && <DemoBadge />}
      <PageHeader
        eyebrow="Today · Main Road Store"
        title="Your shop today — Store manager"
        subtitle="Open the day, count the cash, and check what is low."
      />
      <PeriodSwitch day={day} week={week} month={month} />
    </div>
  );
}
