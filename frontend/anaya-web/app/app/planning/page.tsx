// Planning workbench: calendar, forecast/replenishment, suggestions with
// approve/reject/mark-ordered, OTB budgets + commitments. Per-section
// error states — a failed section never looks like an empty list.
import { Suspense } from 'react';
import OperationsPanel from '@/components/operations/OperationsPanel';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import { listCalendar, listOtbBudgets, listSuggestions } from '@/lib/engines-api';
import { PlanningClient } from '@/components/engines/EnginesClients';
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
  const [calendar, suggestions, budgets] = await Promise.all([
    listCalendar(), listSuggestions(), listOtbBudgets(),
  ]);
  return (
    <div>
      <PageHeader title="Planning — forecast & replenishment" subtitle="Deterministic forecast rules over net actuals, OTB WARN/BLOCK, replenishment suggestions for human approval. No AI model in this slice." />
      <PlanningClient data={{
        calendar: calendar.data ?? [],
        suggestions: suggestions.data?.items ?? [],
        budgets: budgets.data?.items ?? [],
        permissions: session?.permissions ?? [],
        errors: {
          calendar: sectionStateOf(calendar),
          suggestions: sectionStateOf(suggestions),
          budgets: sectionStateOf(budgets),
        },
      }} />
      <OperationsPanel area="planning" permissions={session?.permissions ?? []} />
    </div>
  );
}
