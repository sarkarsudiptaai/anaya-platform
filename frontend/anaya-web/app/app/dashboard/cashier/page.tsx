import { Suspense } from 'react';
import { io } from 'next/cache';
import Dashlet from '@/components/ui/Dashlet';
import KpiCard from '@/components/ui/KpiCard';
import PageHeader from '@/components/ui/PageHeader';
import PeriodSwitch from '@/components/dashboards/PeriodSwitch';
import {
  DashboardBanners, NotWiredYet, TopSellers, cardFace, type SkuBalance,
} from '@/components/dashboards/shared';
import {
  getAllTodaySales, getPosDaySessions, getSkus, getStockBalances,
  todayPeriod, type Sale,
} from '@/lib/api';
import { DEMO } from '@/lib/demo-data';
import { cardStateOf, rollupCardState } from '@/lib/dashboard-state';

const inr = new Intl.NumberFormat('en-IN', {
  style: 'currency', currency: 'INR', maximumFractionDigits: 0,
});
const formatInr = (n: number) => inr.format(n);

function dayOf(iso: string): string {
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Asia/Kolkata', year: 'numeric', month: '2-digit', day: '2-digit',
  }).format(new Date(iso));
}
function completedToday(sales: Sale[], today: string): Sale[] {
  return sales.filter((s) => s.status === 'COMPLETED' && dayOf(s.createdAt) === today);
}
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

/** Cashier dashboard — per-card live/demo; 403/5xx honest on that card. */
export default function CashierDashboardPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading today&apos;s figures…</p>}>
      <CashierDashboardContent />
    </Suspense>
  );
}

async function CashierDashboardContent() {
  await io();
  const period = todayPeriod();
  const [sessions, sales, colgate] = await Promise.all([
    getPosDaySessions(), getAllTodaySales(), skuBalance('Colgate'),
  ]);
  const sessionsState = cardStateOf(sessions);
  const salesState = cardStateOf(sales);
  const rollup = rollupCardState([sessionsState, salesState, colgate.state]);
  const todaysSales = sales.live ? completedToday(sales.data ?? [], period) : [];
  const salesTotal = todaysSales.reduce((sum, s) => sum + s.grandTotal, 0);
  const openSession = sessions.live
    ? (sessions.data?.items.find((s) => s.status === 'OPEN') ?? null) : null;

  const day = (
    <>
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiCard label="Opening cash" sparkTone="teal" {...cardFace(
          sessionsState, sessions.status,
          { value: openSession ? formatInr(openSession.openingCash) : '—',
            sub: openSession ? `till ${openSession.tillId.slice(0, 8)}` : 'no open day session' },
          { value: formatInr(DEMO.openingCash), sub: 'Till 1', spark: [18, 18, 17, 19, 18, 18] },
        )} />
        <KpiCard label="Usual bill" sparkTone="teal" {...cardFace(
          rollup, 0,
          { value: '—', sub: 'no usual-bill figure live yet' },
          { value: formatInr(330), sub: 'Meera Joshi, a regular', spark: [18, 18, 17, 19, 18, 18] },
        )} />
        <KpiCard label="Colgate in stock" sparkTone="teal" {...cardFace(
          colgate.state, colgate.status,
          { value: colgate.balance ? String(colgate.balance.physicalQty) : '—',
            sub: colgate.balance
              ? `${colgate.balance.availableQty} available to sell`
              : 'not in stock at this store' },
          { value: String(DEMO.atpColgate.physical),
            sub: `${DEMO.atpColgate.available} available to sell`,
            spark: [18, 18, 17, 19, 18, 18] },
        )} />
        <KpiCard label="Bills today" sparkTone="teal" {...cardFace(
          salesState, sales.status,
          { value: String(todaysSales.length), sub: `${formatInr(salesTotal)} in sales` },
          { value: String(DEMO.salesToday.bills),
            sub: `${formatInr(DEMO.salesToday.amount)} in sales`,
            spark: [30, 26, 28, 18, 12, 6] },
        )} />
      </div>
      <div className="mt-4 grid grid-cols-1 gap-3 lg:grid-cols-2">
        <Dashlet title="Your day, in order">
          <ol className="list-decimal space-y-1 pl-5 text-sm text-slate-300">
            <li>Open the day</li>
            <li>Sell — scan or search each item; the charged price stands.</li>
            <li>Handle a return — if a customer brings goods back.</li>
            <li>Close the day — count the cash.</li>
          </ol>
        </Dashlet>
        <Dashlet title={rollup === 'demo' ? 'At the till (demo prices)' : 'At the till'}>
          <p className="text-sm text-slate-300">
            {rollup === 'demo'
              ? 'Colgate ₹99 · Toor Dal ₹165 · Amul Milk ₹66. Cash, Card and UPI are all accepted. If the price looks wrong, ask the manager — don’t change it at the till.'
              : 'Prices come from Pricing at sale time — the charged price stands. Cash, Card and UPI are all accepted. If the price looks wrong, ask the manager — don’t change it at the till.'}
          </p>
        </Dashlet>
      </div>
      <div className="mt-4 rounded-lg border border-teal-500/60 bg-slate-900 px-4 py-3">
        <h2 className="text-base font-semibold text-slate-50">What do I do next?</h2>
        <p className="mt-1 text-sm text-slate-300">
          {sessionsState === 'live' && openSession
            ? 'Sell at the till.'
            : sessionsState === 'live'
              ? 'Open the day.'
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
      <DashboardBanners states={[sessionsState, salesState, colgate.state]} />
      <PageHeader eyebrow="Today" title="Your day — Cashier"
        subtitle="Open the till, sell, handle returns, close the day." />
      <PeriodSwitch day={day} week={week} month={month} />
    </div>
  );
}
