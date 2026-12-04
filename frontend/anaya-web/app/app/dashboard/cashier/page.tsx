import { Suspense } from 'react';
import { io } from 'next/cache';

import Dashlet from '@/components/ui/Dashlet';
import KpiCard from '@/components/ui/KpiCard';
import PageHeader from '@/components/ui/PageHeader';
import PeriodSwitch from '@/components/dashboards/PeriodSwitch';
import {
  getAllTodaySales,
  getPosDaySessions,
  getSkus,
  getStockBalances,
  todayPeriod,
  type Sale,
  type StockBalance,
} from '@/lib/api';
import { DEMO } from '@/lib/demo-data';

const inr = new Intl.NumberFormat('en-IN', {
  style: 'currency',
  currency: 'INR',
  maximumFractionDigits: 0,
});
const formatInr = (n: number) => inr.format(n);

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

function dayOf(iso: string): string {
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Asia/Kolkata',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(new Date(iso));
}

function completedToday(sales: Sale[], today: string): Sale[] {
  return sales.filter(
    (s) => s.status === 'COMPLETED' && dayOf(s.createdAt) === today,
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
 * Cashier dashboard — "Your day". Content and wording from
 * anaya-user-journey-clean/entry/dashboard-cashier.html.
 * Live: the open day session (opening cash, till), today's COMPLETED sales
 * (bills + total), and the Colgate stock balance (by name search, as in the
 * Catalog exit check). The "usual bill" is Meera Joshi's regular — no live
 * source in scope for v1.
 */
export default function CashierDashboardPage() {
  return (
    <Suspense
      fallback={
        <p className="text-sm text-slate-400">Loading today&apos;s figures…</p>
      }
    >
      <CashierDashboardContent />
    </Suspense>
  );
}

// "Today" is request-time data — await io() before reading the clock, so
// this renders on every request instead of reusing a build-time date.
async function CashierDashboardContent() {
  await io();
  const period = todayPeriod();
  const [sessions, sales, colgate] = await Promise.all([
    getPosDaySessions(),
    getAllTodaySales(),
    skuBalance('Colgate'),
  ]);
  const live = sessions.live && sales.live && colgate.live;

  const todaysSales = live ? completedToday(sales.data ?? [], period) : [];
  const billsToday = live ? todaysSales.length : DEMO.salesToday.bills;
  const salesTotal = live
    ? todaysSales.reduce((sum, s) => sum + s.grandTotal, 0)
    : DEMO.salesToday.amount;
  const openSession = live
    ? (sessions.data?.items.find((s) => s.status === 'OPEN') ?? null)
    : null;

  const day = (
    <>
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiCard
          label="Opening cash"
          value={
            live
              ? openSession
                ? formatInr(openSession.openingCash)
                : '—'
              : formatInr(DEMO.openingCash)
          }
          sub={
            live
              ? openSession
                ? `till ${openSession.tillId.slice(0, 8)}`
                : 'no open day session'
              : 'Till 1'
          }
          spark={live ? undefined : [18, 18, 17, 19, 18, 18]}
          sparkTone="teal"
        />
        <KpiCard
          label="Usual bill"
          // ₹330 is Meera Joshi's usual bill on dashboard-cashier.html and
          // the POS exit check's worked sale (grandTotal 330).
          value={live ? '—' : formatInr(330)}
          sub={
            live ? 'no usual-bill figure live yet' : 'Meera Joshi, a regular'
          }
          spark={live ? undefined : [18, 18, 17, 19, 18, 18]}
          sparkTone="teal"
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
          spark={live ? undefined : [18, 18, 17, 19, 18, 18]}
          sparkTone="teal"
        />
        <KpiCard
          label="Bills today"
          value={String(billsToday)}
          sub={
            live
              ? `${formatInr(salesTotal)} in sales`
              : `${formatInr(DEMO.salesToday.amount)} in sales`
          }
          spark={live ? undefined : [30, 26, 28, 18, 12, 6]}
          sparkTone="teal"
        />
      </div>
      <div className="mt-4 grid grid-cols-1 gap-3 lg:grid-cols-2">
        <Dashlet title="Your day, in order">
          <ol className="list-decimal space-y-1 pl-5 text-sm text-slate-300">
            <li>Open the day</li>
            <li>Sell — Meera Joshi is a regular; her usual bill is ₹330.</li>
            <li>Handle a return — if a customer brings goods back.</li>
            <li>Close the day — count the cash.</li>
          </ol>
        </Dashlet>
        {live ? (
          <Dashlet title="At the till">
            <p className="text-sm text-slate-300">
              Prices come from Pricing at sale time — the charged price
              stands. Cash, Card and UPI are all accepted. If the price looks
              wrong, ask the manager — don&apos;t change it at the till.
            </p>
          </Dashlet>
        ) : (
          <Dashlet title="At the till">
            <p className="text-sm text-slate-300">
              Colgate ₹99 · Toor Dal ₹165 · Amul Milk ₹66. Cash, Card and UPI
              are all accepted. If the price looks wrong, ask the manager —
              don&apos;t change it at the till.
            </p>
          </Dashlet>
        )}
      </div>
      <div className="mt-4 rounded-lg border border-teal-500/60 bg-slate-900 px-4 py-3">
        <h2 className="text-base font-semibold text-slate-50">
          What do I do next?
        </h2>
        <p className="mt-1 text-sm text-slate-300">Open the day.</p>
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
        title="Your day — Cashier"
        subtitle="Count the ₹5,000, open Till 1, and start selling."
      />
      <PeriodSwitch day={day} week={week} month={month} />
    </div>
  );
}
