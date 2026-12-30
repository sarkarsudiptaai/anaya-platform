// DPDP readiness centre — privacy profile/notice, retention, rights &
// grievance register, breach register, processor register. Live-first
// through tenant settings; honest unreachable state, no demo data.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import PrivacyClient from '@/components/privacy/PrivacyClient';
import { getSessionUser } from '@/lib/auth';
import { getDpdpState } from '@/lib/dpdp-api';

export default function Page() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading privacy centre…</p>}>
      <Content />
    </Suspense>
  );
}

async function Content() {
  await io();
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  const state = await getDpdpState();
  return (
    <div>
      <PageHeader
        title="Privacy & DPDP readiness"
        subtitle="Notice and purposes, retention, data-principal rights, breach and processor registers — your shop as Data Fiduciary, organised in one place."
      />
      {!state.live ? (
        <p className="rounded-lg border border-red-500/40 p-3 text-sm">
          Privacy settings could not be loaded ({state.kind}) — check services
          and platform.config.read permission. Nothing is shown from demo data.
        </p>
      ) : (
        <PrivacyClient
          profile={state.profile}
          rights={state.rights}
          breaches={state.breaches}
          processors={state.processors}
          canWrite={permissions.includes('platform.config.manage')}
          today={new Date().toISOString().slice(0, 10)}
        />
      )}
    </div>
  );
}
