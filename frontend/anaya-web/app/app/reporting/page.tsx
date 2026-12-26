// Reporting workbench: KPI coverage, named-KPI compute, schedules.
// Per-section error states.
import { Suspense } from 'react';
import OperationsPanel from '@/components/operations/OperationsPanel';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import { kpiCoverage, listSchedules, snapshotFreshness } from '@/lib/engines-api';
import { ReportingClient } from '@/components/engines/EnginesClients';
import { getSessionUser } from '@/lib/auth';
import { sectionStateOf } from '@/lib/section-state';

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
  const [coverage, schedules, freshness] = await Promise.all([
    kpiCoverage(), listSchedules(), snapshotFreshness(),
  ]);
  return (
    <div>
      <PageHeader title="Reporting — KPI coverage & dashlets" subtitle="D8 KPI catalog with fed/unfed named honestly, named-KPI compute, snapshot freshness, report schedules as delivery intents." />
      <ReportingClient data={{
        coverage: coverage.data,
        schedules: schedules.data ?? [],
        staleCount: freshness.data?.staleCount ?? null,
        permissions: session?.permissions ?? [],
        errors: {
          coverage: sectionStateOf(coverage),
          schedules: sectionStateOf(schedules),
          freshness: sectionStateOf(freshness),
        },
      }} />
      <OperationsPanel area="reporting" permissions={session?.permissions ?? []} />
    </div>
  );
}
