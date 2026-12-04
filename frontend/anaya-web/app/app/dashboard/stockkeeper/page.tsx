import { Suspense } from 'react';
import { io } from 'next/cache';

import Dashlet from '@/components/ui/Dashlet';
import KpiCard from '@/components/ui/KpiCard';
import PageHeader from '@/components/ui/PageHeader';
import PeriodSwitch from '@/components/dashboards/PeriodSwitch';
import {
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

function stockCard(
  label: string,
  live: boolean,
  balance: StockBalance | null,
  demoQty: number,
  demoTrend: { direction: 'up' | 'down'; text: string } | null,
  demoSub: string,
) {
  return (
    <KpiCard
      label={label}
      value={
        live ? (balance ? String(balance.physicalQty) : '—') : String(demoQty)
      }
      trend={live ? undefined : (demoTrend ?? undefined)}
      sub={
        live
          ? balance
            ? `${balance.availableQty} available to sell`
            : 'not in stock at this store'
          : demoTrend
            ? undefined
            : demoSub
      }
    />
  );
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
 * Stock Keeper dashboard — "Your day". Content and wording from
 * anaya-user-journey-clean/entry/dashboard-stockkeeper.html.
 * Live: stock balances for Colgate, Toor Dal and Amul Milk (by name search,
 * as in the Catalog exit check). The delivery has no live source in scope
 * for v1.
 */
export default function StockkeeperDashboardPage() {
  return (
    <Suspense
      fallback={
        <p className="text-sm text-slate-400">Loading today&apos;s figures…</p>
      }
    >
      <StockkeeperDashboardContent />
    </Suspense>
  );
}

// Live data is request-time — await io() before fetching, so this renders
// on every request instead of prerendering against a dead gateway.
async function StockkeeperDashboardContent() {
  await io();
  const [colgate, toorDal, amulMilk] = await Promise.all([
    skuBalance('Colgate'),
    skuBalance('Toor Dal'),
    skuBalance('Amul Milk'),
  ]);
  const live = colgate.live && toorDal.live && amulMilk.live;

  const day = (
    <>
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        {stockCard(
          'Colgate in stock',
          live,
          colgate.balance,
          DEMO.atpColgate.physical,
          null,
          `${DEMO.atpColgate.available} available to sell`,
        )}
        {stockCard(
          'Toor Dal left',
          live,
          toorDal.balance,
          DEMO.lowStock[0].qty,
          { direction: 'down', text: 'low' },
          '',
        )}
        {stockCard(
          'Amul Milk in stock',
          live,
          amulMilk.balance,
          DEMO.lowStock[1].qty,
          { direction: 'up', text: 'plenty' },
          '',
        )}
        <KpiCard
          label="Delivery today"
          value={live ? '—' : '1'}
          sub={
            live ? 'deliveries feed not wired yet' : 'from Anaya Wholesale'
          }
        />
      </div>
      <div className="mt-4 grid grid-cols-1 gap-3 lg:grid-cols-2">
        <Dashlet title="Your day, in order">
          <ol className="list-decimal space-y-1 pl-5 text-sm text-slate-300">
            <li>
              Receive stock — count what arrived, note anything short or
              broken.
            </li>
            <li>
              Check stock — Colgate: 28 in stock, 18 available to sell. Toor
              Dal is low.
            </li>
            <li>Move stock — send stock where it is needed.</li>
            <li>Order stock — tell the manager what is running low.</li>
          </ol>
        </Dashlet>
        <Dashlet title="Remember">
          <p className="text-sm text-slate-300">
            Goods that come back from customers stay aside until you have
            looked at them. Only good goods go back on the shelf. Stock
            reports show what ran out, what is getting old, and what was lost
            or damaged.
          </p>
        </Dashlet>
      </div>
      <div className="mt-4 rounded-lg border border-teal-500/60 bg-slate-900 px-4 py-3">
        <h2 className="text-base font-semibold text-slate-50">
          What do I do next?
        </h2>
        <p className="mt-1 text-sm text-slate-300">Receive stock.</p>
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
        title="Your day — Stock keeper"
        subtitle="A delivery from Anaya Wholesale is expected today."
      />
      <PeriodSwitch day={day} week={week} month={month} />
    </div>
  );
}
