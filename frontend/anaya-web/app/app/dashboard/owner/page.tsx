import { Suspense } from 'react';
import { io } from 'next/cache';

import Dashlet from '@/components/ui/Dashlet';
import KpiCard from '@/components/ui/KpiCard';
import PageHeader from '@/components/ui/PageHeader';
import PeriodSwitch from '@/components/dashboards/PeriodSwitch';
import {
  getAllTodaySales,
  getKpiValue,
  getPosDaySessions,
  todayPeriod,
  type Sale,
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
 * Owner dashboard — "Your shop today". Content and wording from
 * anaya-user-journey-clean/entry/dashboard-owner.html.
 * Live: K01 (net sales today) + today's COMPLETED sales + day sessions.
 * Profit and approvals have no live source in scope for v1, so live mode
 * shows them as not yet available rather than as demo figures.
 */
export default function OwnerDashboardPage() {
  return (
    <Suspense
      fallback={
        <p className="text-sm text-slate-400">Loading today&apos;s figures…</p>
      }
    >
      <OwnerDashboardContent />
    </Suspense>
  );
}

// "Today" is request-time data — await io() before reading the clock, so
// this renders on every request instead of reusing a build-time date.
async function OwnerDashboardContent() {
  await io();
  const period = todayPeriod();
  const [k01, sales, sessions] = await Promise.all([
    getKpiValue('K01', period),
    getAllTodaySales(),
    getPosDaySessions(),
  ]);
  // K01 is absent (404) until the first sale lands — that is a live, empty
  // shop, not demo. Live = sales + sessions reachable; K01 only enriches.
  const live = sales.live && sessions.live;

  const todaysSales = live ? completedToday(sales.data ?? [], period) : [];
  const billsToday = live ? todaysSales.length : DEMO.salesToday.bills;
  const salesToday = live
    ? (k01.data?.value ??
      todaysSales.reduce((sum, s) => sum + s.grandTotal, 0))
    : DEMO.salesToday.amount;
  const openSession = live
    ? (sessions.data?.items.find((s) => s.status === 'OPEN') ?? null)
    : null;

  const day = (
    <>
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiCard
          label="Sales today"
          value={live ? formatInr(salesToday) : formatInr(DEMO.salesToday.amount)}
          trend={
            live
              ? undefined
              : {
                  direction: 'up',
                  text: `up on last week · ${DEMO.salesToday.bills} bills`,
                }
          }
          sub={live ? `${billsToday} bills` : undefined}
          spark={live ? undefined : [30, 26, 28, 18, 12, 6]}
          sparkTone="green"
        />
        <KpiCard
          label="Money in the till"
          value={
            live
              ? openSession
                ? formatInr(openSession.openingCash)
                : '—'
              : formatInr(DEMO.tillCash)
          }
          sub={
            live
              ? openSession
                ? `cash at open · till ${openSession.tillId.slice(0, 8)}`
                : 'no open day session'
              : `cash ${formatInr(DEMO.openingCash)} at open, plus today's cash sales`
          }
          spark={live ? undefined : [30, 26, 28, 18, 12, 6]}
          sparkTone="teal"
        />
        <KpiCard
          label="Profit this week"
          value={live ? '—' : formatInr(DEMO.profitThisWeek)}
          trend={
            live
              ? undefined
              : { direction: 'up', text: 'after the cost of goods' }
          }
          sub={live ? 'recorded — awaiting cost of goods' : undefined}
          spark={live ? undefined : [30, 26, 28, 18, 12, 6]}
          sparkTone="green"
        />
        <KpiCard
          label="Needs you"
          // "2" is the figure on dashboard-owner.html: 1 return to approve
          // + 1 bill to pay. DEMO.approvalsPending (5 total, 3 owner) is the
          // wider approvals queue on what-needs-you.html, not this card.
          value={live ? '—' : '2'}
          sub={
            live
              ? 'approvals feed not wired yet'
              : '1 return to approve · 1 bill to pay'
          }
          spark={live ? undefined : [18, 17, 19, 18, 17, 18]}
          sparkTone="amber"
        />
      </div>
      <div className="mt-4 grid grid-cols-1 gap-3 lg:grid-cols-2">
        {live ? (
          <Dashlet title="My approvals">
            <p className="text-sm text-slate-400">
              The live approvals feed is not wired yet — returns and supplier
              bills arrive through Returns and Finance, and no list endpoint
              is in scope for v1.
            </p>
          </Dashlet>
        ) : (
          <Dashlet
            title="My approvals"
            pill={{ label: 'needs you', tone: 'red' }}
          >
            <div className="flex items-start justify-between gap-3 border-b border-slate-800 py-2 text-sm last:border-0">
              <div>
                <div>
                  <b>Meera Joshi&apos;s Toor Dal, ₹165</b>
                </div>
                <div className="text-slate-400">
                  Check the goods, then give the money back
                </div>
              </div>
            </div>
            <div className="flex items-start justify-between gap-3 border-b border-slate-800 py-2 text-sm last:border-0">
              <div>
                <div>
                  <b>Supplier bill, ₹18,900</b>
                </div>
                <div className="text-slate-400">
                  Due this week — check what arrived first
                </div>
              </div>
            </div>
          </Dashlet>
        )}
        <Dashlet title="Your work">
          <ul className="list-disc space-y-1 pl-5 text-sm text-slate-300">
            <li>
              Setting up your business — company, shops, tills, team, goods,
              tax, suppliers, payments.
            </li>
            <li>
              How head office, shops and tills fit together — and how sales
              come back up to you.
            </li>
            <li>
              How your business is doing — today&apos;s picture and all the
              reports.
            </li>
            <li>
              See reports — sales, profit, stock, and what is selling best.
            </li>
            <li>
              Money and profit — what came in, what went out, what is left.
            </li>
            <li>Pay suppliers — one bill is due this week.</li>
            <li>Plan next week — what sold, what to order again.</li>
          </ul>
        </Dashlet>
      </div>
      <div className="mt-4 rounded-lg border border-teal-500/60 bg-slate-900 px-4 py-3">
        <h2 className="text-base font-semibold text-slate-50">
          What do I do next?
        </h2>
        <p className="mt-1 text-sm text-slate-300">
          Check this week&apos;s money.
        </p>
      </div>
    </>
  );

  const week = live ? (
    <NotWiredYet title="This week" />
  ) : (
    <>
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiCard
          label="Profit this week"
          value={formatInr(DEMO.profitThisWeek)}
          trend={{ direction: 'up', text: 'after the cost of goods' }}
          spark={[30, 26, 28, 18, 12, 6]}
          sparkTone="green"
        />
      </div>
      <div className="mt-4 grid grid-cols-1 gap-3 lg:grid-cols-2">
        <TopSellers />
      </div>
    </>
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
        title="Your shop today — Owner"
        subtitle="Sales are up — one supplier bill is due this week."
      />
      <PeriodSwitch day={day} week={week} month={month} />
    </div>
  );
}
