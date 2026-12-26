// Slice B onboarding: checklist + business details persisted server-side
// (platform settings), resumable after refresh / on another device.
import { Suspense } from 'react';
import { io } from 'next/cache';
import OnboardingClient from '@/components/onboarding/OnboardingClient';
import { getSessionUser } from '@/lib/auth';
import { getOnboardingState } from '@/lib/platform-api';

export default function Page() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading setup…</p>}>
      <Content />
    </Suspense>
  );
}

async function Content() {
  await io();
  const [session, state] = await Promise.all([getSessionUser(), getOnboardingState()]);
  return (
    <div>
      <h1 className="text-2xl font-semibold text-ink-strong">Set up your shop</h1>
      <OnboardingClient
        initialBusiness={state.business}
        initialChecklist={state.checklist}
        serverLive={state.live}
        signedIn={Boolean(session)}
      />
    </div>
  );
}
