// Slice 13 Wave D workbench (consolidated), live through the Gateway;
// honest unreachable/forbidden state, no demo figures.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import { approvalsInbox, listExecutions, listRules, verifyAudit } from '@/lib/engines-api';
import { ExceptionsClient } from '@/components/engines/EnginesClients';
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
  const [rules, inbox, executions, audit] = await Promise.all([listRules(), approvalsInbox(), listExecutions(), verifyAudit()]);
  const live = rules.live;
  return (
    <div>
      <PageHeader title="Exceptions — detection & approvals" subtitle="Deterministic detection rules, cases with severity/SLA, single approvals inbox. Nothing executes without human approval." />
      {!live && (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          Backend unreachable or permission missing — no figures shown rather than demo values.
        </div>
      )}
      <ExceptionsClient data={{ rules: rules.data ?? [], pending: inbox.data?.pendingApprovals ?? [], openCases: inbox.data?.openCases ?? [], executions: executions.data ?? [], audit: audit.data, permissions }} />
    </div>
  );
}
