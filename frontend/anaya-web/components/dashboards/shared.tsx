// Shared dashboard pieces with per-card live/demo/honest-error states.
// Demo figures appear ONLY on cards whose own source is unreachable and
// are labelled demo; 403/5xx cards show "—" with the reason, never demo.
import Dashlet from '@/components/ui/Dashlet';
import { DEMO } from '@/lib/demo-data';
import {
  anyDemo, anyHardError, cardErrorSub, type CardState,
} from '@/lib/dashboard-state';
import type { StockBalance } from '@/lib/api';

export type SkuBalance = {
  state: CardState; status: number; balance: StockBalance | null;
};

export function DashboardBanners({ states }: { states: CardState[] }) {
  return (
    <>
      {anyDemo(states) && (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          Demo data on the cards marked demo — backend unreachable for those
          figures. Cards without the demo mark show live figures.
        </div>
      )}
      {anyHardError(states) && (
        <div role="alert" className="mb-4 rounded-lg border border-red-500 bg-red-500/10 px-4 py-2 text-sm font-semibold text-red-300">
          Some figures are unavailable (permission or service error) — shown
          as — with the reason, never replaced by demo data.
        </div>
      )}
    </>
  );
}

type CardFace = {
  value: string; sub?: string;
  trend?: { direction: 'up' | 'down' | 'flat'; text: string };
  spark?: number[];
};

/** Pick a KPI card face by its own source state. */
export function cardFace(
  state: CardState, status: number, live: CardFace, demo: CardFace,
): CardFace {
  if (state === 'live') return live;
  if (state === 'demo')
    return { ...demo, sub: demo.sub ? `${demo.sub} · demo` : 'demo data' };
  return { value: '—', sub: cardErrorSub(state, status) };
}

export function TopSellers({ state }: { state: CardState }) {
  if (state === 'demo') {
    return (
      <Dashlet title="What sold this week (demo)">
        {DEMO.weeklyTopSellers.map((row) => (
          <div key={row.sku} className="flex items-center justify-between border-b border-slate-800 py-2 text-sm last:border-0">
            <span>{row.sku}</span>
            <span className="font-semibold">{row.qty} sold</span>
          </div>
        ))}
      </Dashlet>
    );
  }
  return <NotWiredYet title="What sold this week" state={state} />;
}

export function NotWiredYet({ title, state }: { title: string; state: CardState }) {
  return (
    <Dashlet title={title}>
      <p className="text-sm text-slate-400">
        {state === 'live'
          ? 'Not wired to live data yet — the Reporting service records daily KPI values (K01); weekly and monthly rollups are a later step.'
          : state === 'demo'
            ? 'Demo figures for this view are not established — only the day view carries demo data.'
            : `Unavailable — ${cardErrorSub(state) ?? 'the service did not answer'}. No demo figures are shown instead.`}
      </p>
    </Dashlet>
  );
}
