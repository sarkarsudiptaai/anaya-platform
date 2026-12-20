// Slice 13 Wave D workbench (consolidated), live through the Gateway;
// honest unreachable/forbidden state, no demo figures.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import { kpiCoverage, listSchedules, snapshotFreshness } from '@/lib/engines-api';
import { ReportingClient } from '@/components/engines/EnginesClients';
import { getSessionUser } from '@/lib/auth';

export default function Page() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading…</p>}>
      <Content />
    </Suspense>
  );
}

async function Content() {
  await io();
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  const [coverage, schedules, freshness] = await Promise.all([kpiCoverage(), listSchedules(), snapshotFreshness()]);
  const live = coverage.live;
  return (
    <div>
      <PageHeader title="Reporting — KPI coverage & dashlets" subtitle="D8 KPI catalog with fed/unfed named honestly, named-KPI compute, snapshot freshness, report schedules as delivery intents." />
      {!live && (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          Backend unreachable or permission missing — no figures shown rather than demo values.
        </div>
      )}
      <ReportingClient data={{ coverage: coverage.data, schedules: schedules.data ?? [], staleCount: freshness.data?.staleCount ?? null, permissions }} />
    </div>
  );
}
