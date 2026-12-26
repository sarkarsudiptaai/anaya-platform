// Exceptions workbench: detection rules, cases with lifecycle + notes,
// single approvals inbox. Per-section error states.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import {
  approvalsInbox, listCases, listExecutions, listRules, verifyAudit,
} from '@/lib/engines-api';
import { ExceptionsClient } from '@/components/engines/EnginesClients';
import { getSessionUser } from '@/lib/auth';
import { sectionStateOf } from '@/lib/section-state';
import type { ExceptionCaseRow } from '@/lib/engines-shared';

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
  const [rules, inbox, executions, audit, cases] = await Promise.all([
    listRules(), approvalsInbox(), listExecutions(), verifyAudit(), listCases(),
  ]);
  // Case list (all statuses, for close) merged with inbox severity/SLA.
  const inboxById = new Map((inbox.data?.openCases ?? []).map((c) => [c.id, c]));
  const merged: ExceptionCaseRow[] = (cases.data?.items ?? []).map((c) => {
    const extra = inboxById.get(c.id);
    return {
      ...c,
      severity: extra?.severity ?? c.severity ?? null,
      ruleCode: extra?.ruleCode ?? c.ruleCode ?? null,
      slaDueAt: extra?.slaDueAt ?? c.slaDueAt ?? null,
      escalationLevel: extra?.escalationLevel ?? c.escalationLevel ?? 0,
    };
  });
  // Inbox-only cases (if the case list failed) still show with actions.
  for (const c of inbox.data?.openCases ?? [])
    if (!merged.some((m) => m.id === c.id)) merged.push(c);
  return (
    <div>
      <PageHeader title="Exceptions — detection & approvals" subtitle="Deterministic detection rules, cases with severity/SLA, single approvals inbox. Nothing executes without human approval." />
      <ExceptionsClient data={{
        rules: rules.data ?? [],
        pending: inbox.data?.pendingApprovals ?? [],
        cases: merged,
        executions: executions.data ?? [],
        audit: audit.data,
        permissions: session?.permissions ?? [],
        errors: {
          rules: sectionStateOf(rules),
          inbox: sectionStateOf(inbox),
          executions: sectionStateOf(executions),
          audit: sectionStateOf(audit),
          cases: sectionStateOf(cases),
        },
      }} />
    </div>
  );
}
