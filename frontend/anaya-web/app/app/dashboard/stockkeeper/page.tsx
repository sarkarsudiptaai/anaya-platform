import { Suspense } from 'react';
import { io } from 'next/cache';
import Dashlet from '@/components/ui/Dashlet';
import KpiCard from '@/components/ui/KpiCard';
import PageHeader from '@/components/ui/PageHeader';
import PeriodSwitch from '@/components/dashboards/PeriodSwitch';
import {
  DashboardBanners, NotWiredYet, TopSellers, cardFace, type SkuBalance,
} from '@/components/dashboards/shared';
import { getSkus, getStockBalances } from '@/lib/api';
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

function stockCard(label: string, bal: SkuBalance, demoQty: number,
  demoTrend: { direction: 'up' | 'down'; text: string } | null, demoSub: string) {
  return (
    <KpiCard label={label} {...cardFace(
      bal.state, bal.status,
      { value: bal.balance ? String(bal.balance.physicalQty) : '—',
        sub: bal.balance
          ? `${bal.balance.availableQty} available to sell`
          : 'not in stock at this store' },
      { value: String(demoQty), trend: demoTrend ?? undefined,
        sub: demoTrend ? undefined : demoSub },
    )} />
  );
}

/** Stock Keeper dashboard — per-card live/demo; 403/5xx honest per card. */
export default function StockkeeperDashboardPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading today&apos;s figures…</p>}>
      <StockkeeperDashboardContent />
    </Suspense>
  );
}

async function StockkeeperDashboardContent() {
  await io();
  const [colgate, toorDal, amulMilk] = await Promise.all([
    skuBalance('Colgate'), skuBalance('Toor Dal'), skuBalance('Amul Milk'),
  ]);
  const rollup = rollupCardState([colgate.state, toorDal.state, amulMilk.state]);

  const day = (
    <>
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        {stockCard('Colgate in stock', colgate, DEMO.atpColgate.physical, null,
          `${DEMO.atpColgate.available} available to sell`)}
        {stockCard('Toor Dal left', toorDal, DEMO.lowStock[0].qty,
          { direction: 'down', text: 'low' }, '')}
        {stockCard('Amul Milk in stock', amulMilk, DEMO.lowStock[1].qty,
          { direction: 'up', text: 'plenty' }, '')}
        <KpiCard label="Delivery today" {...cardFace(
          rollup, 0,
          { value: '—', sub: 'deliveries feed not wired yet' },
          { value: '1', sub: 'from Anaya Wholesale' },
        )} />
      </div>
      <div className="mt-4 grid grid-cols-1 gap-3 lg:grid-cols-2">
        <Dashlet title="Your day, in order">
          <ol className="list-decimal space-y-1 pl-5 text-sm text-slate-300">
            <li>Receive stock — count what arrived, note anything short or broken.</li>
            <li>Check stock — what is available to sell, and what is low.</li>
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
        <h2 className="text-base font-semibold text-slate-50">What do I do next?</h2>
        <p className="mt-1 text-sm text-slate-300">Receive stock, then check what is low.</p>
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
      <DashboardBanners states={[colgate.state, toorDal.state, amulMilk.state]} />
      <PageHeader eyebrow="Today" title="Your day — Stock keeper"
        subtitle="Receive stock, check what is low, keep shelves full." />
      <PeriodSwitch day={day} week={week} month={month} />
    </div>
  );
}
