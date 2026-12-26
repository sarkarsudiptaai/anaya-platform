import { Suspense } from 'react';
import { io } from 'next/cache';
import Dashlet from '@/components/ui/Dashlet';
import KpiCard from '@/components/ui/KpiCard';
import PageHeader from '@/components/ui/PageHeader';
import PeriodSwitch from '@/components/dashboards/PeriodSwitch';
import {
  DashboardBanners, NotWiredYet, TopSellers, cardFace,
} from '@/components/dashboards/shared';
import {
  getAllTodaySales, getKpiValue, getPosDaySessions, todayPeriod, type Sale,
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

/**
 * Owner dashboard — per-card live/demo: demo only when that card's own
 * source is unreachable; 403/5xx show an honest error on that card only.
 * K01 404 = no value recorded yet (live empty), never demo.
 */
export default function OwnerDashboardPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading today&apos;s figures…</p>}>
      <OwnerDashboardContent />
    </Suspense>
  );
}

async function OwnerDashboardContent() {
  await io();
  const period = todayPeriod();
  const [k01, sales, sessions] = await Promise.all([
    getKpiValue('K01', period), getAllTodaySales(), getPosDaySessions(),
  ]);
  const salesState = cardStateOf(sales);
  const sessionsState = cardStateOf(sessions);
  const rollup = rollupCardState([salesState, sessionsState]);
  const todaysSales = sales.live ? completedToday(sales.data ?? [], period) : [];
  const salesToday = k01.data?.value
    ?? todaysSales.reduce((sum, s) => sum + s.grandTotal, 0);
  const openSession = sessions.live
    ? (sessions.data?.items.find((s) => s.status === 'OPEN') ?? null) : null;

  const day = (
    <>
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiCard label="Sales today" sparkTone="green" {...cardFace(
          salesState, sales.status,
          { value: formatInr(salesToday), sub: `${todaysSales.length} bills` },
          { value: formatInr(DEMO.salesToday.amount),
            trend: { direction: 'up', text: `up on last week · ${DEMO.salesToday.bills} bills` },
            spark: [30, 26, 28, 18, 12, 6] },
        )} />
        <KpiCard label="Money in the till" sparkTone="teal" {...cardFace(
          sessionsState, sessions.status,
          { value: openSession ? formatInr(openSession.openingCash) : '—',
            sub: openSession
              ? `cash at open · till ${openSession.tillId.slice(0, 8)}`
              : 'no open day session' },
          { value: formatInr(DEMO.tillCash),
            sub: `cash ${formatInr(DEMO.openingCash)} at open, plus today's cash sales`,
            spark: [30, 26, 28, 18, 12, 6] },
        )} />
        <KpiCard label="Profit this week" sparkTone="green" {...cardFace(
          rollup, 0,
          { value: '—', sub: 'profit feed not wired yet' },
          { value: formatInr(DEMO.profitThisWeek),
            trend: { direction: 'up', text: 'after the cost of goods' },
            spark: [30, 26, 28, 18, 12, 6] },
        )} />
        <KpiCard label="Needs you" sparkTone="amber" {...cardFace(
          rollup, 0,
          { value: '—', sub: 'approvals feed not wired yet' },
          { value: '2', sub: '1 return to approve · 1 bill to pay',
            spark: [18, 17, 19, 18, 17, 18] },
        )} />
      </div>
      <div className="mt-4 grid grid-cols-1 gap-3 lg:grid-cols-2">
        {rollup === 'demo' ? (
          <Dashlet title="My approvals (demo)" pill={{ label: 'needs you', tone: 'red' }}>
            <div className="flex items-start justify-between gap-3 border-b border-slate-800 py-2 text-sm last:border-0">
              <div>
                <div><b>Meera Joshi&apos;s Toor Dal, ₹165</b></div>
                <div className="text-slate-400">Check the goods, then give the money back</div>
              </div>
            </div>
            <div className="flex items-start justify-between gap-3 border-b border-slate-800 py-2 text-sm last:border-0">
              <div>
                <div><b>Supplier bill, ₹18,900</b></div>
                <div className="text-slate-400">Due this week — check what arrived first</div>
              </div>
            </div>
          </Dashlet>
        ) : (
          <Dashlet title="My approvals">
            <p className="text-sm text-slate-400">
              {rollup === 'live'
                ? 'The live approvals feed is not wired yet — returns and supplier bills arrive through Returns and Finance.'
                : 'Approvals unavailable right now — no demo items are shown instead.'}
            </p>
          </Dashlet>
        )}
        <Dashlet title="Your work">
          <ul className="list-disc space-y-1 pl-5 text-sm text-slate-300">
            <li>Setting up your business — company, shops, tills, team, goods, tax, suppliers, payments.</li>
            <li>How head office, shops and tills fit together — and how sales come back up to you.</li>
            <li>How your business is doing — today&apos;s picture and all the reports.</li>
            <li>See reports — sales, profit, stock, and what is selling best.</li>
            <li>Money and profit — what came in, what went out, what is left.</li>
            <li>Pay suppliers when bills fall due.</li>
            <li>Plan next week — what sold, what to order again.</li>
          </ul>
        </Dashlet>
      </div>
      <div className="mt-4 rounded-lg border border-teal-500/60 bg-slate-900 px-4 py-3">
        <h2 className="text-base font-semibold text-slate-50">What do I do next?</h2>
        <p className="mt-1 text-sm text-slate-300">
          {sessionsState === 'live' && !openSession
            ? 'Open the day at the till.'
            : 'Check today’s sales and the till.'}
        </p>
      </div>
    </>
  );

  const week = rollup === 'demo' ? (
    <>
      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiCard label="Profit this week (demo)" value={formatInr(DEMO.profitThisWeek)}
          trend={{ direction: 'up', text: 'after the cost of goods' }}
          spark={[30, 26, 28, 18, 12, 6]} sparkTone="green" />
      </div>
      <div className="mt-4 grid grid-cols-1 gap-3 lg:grid-cols-2">
        <TopSellers state={rollup} />
      </div>
    </>
  ) : <NotWiredYet title="This week" state={rollup} />;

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
      <DashboardBanners states={[salesState, sessionsState]} />
      <PageHeader eyebrow="Today" title="Your shop today — Owner"
        subtitle="Sales, till cash and approvals for today." />
      <PeriodSwitch day={day} week={week} month={month} />
    </div>
  );
}
