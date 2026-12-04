'use client';

import { useState, type ReactNode } from 'react';

export type Period = 'Day' | 'Week' | 'Month';

const PERIODS: Period[] = ['Day', 'Week', 'Month'];

/**
 * Day/Week/Month switch for a dashboard. Local state only — it swaps between
 * the three server-rendered blocks the page passes in. No refetch in v1:
 * the week/month blocks carry the figures the page already loaded.
 */
export default function PeriodSwitch({
  day,
  week,
  month,
}: {
  day: ReactNode;
  week: ReactNode;
  month: ReactNode;
}) {
  const [period, setPeriod] = useState<Period>('Day');

  return (
    <div>
      <div
        role="tablist"
        aria-label="Period"
        className="mb-4 inline-flex gap-1 rounded-lg border border-slate-700 bg-slate-900 p-1"
      >
        {PERIODS.map((p) => (
          <button
            key={p}
            type="button"
            role="tab"
            aria-selected={period === p}
            onClick={() => setPeriod(p)}
            className={
              period === p
                ? 'rounded-md bg-teal-500 px-4 py-1.5 text-sm font-semibold text-slate-950'
                : 'rounded-md px-4 py-1.5 text-sm font-semibold text-slate-300 hover:text-slate-50'
            }
          >
            {p}
          </button>
        ))}
      </div>
      {period === 'Day' ? day : period === 'Week' ? week : month}
    </div>
  );
}
