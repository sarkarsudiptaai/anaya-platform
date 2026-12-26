// Slice B: business details persist server-side (platform settings)
// when signed in; before sign-in the form keeps a device draft and says
// so plainly. No fabricated defaults.
import { Suspense } from 'react';
import { io } from 'next/cache';
import { BusinessDetailsForm } from '@/components/onboarding/OnboardingClient';
import { getSessionUser } from '@/lib/auth';
import { getOnboardingState } from '@/lib/platform-api';

export default function BusinessDetailsPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading…</p>}>
      <Content />
    </Suspense>
  );
}

async function Content() {
  await io();
  const session = await getSessionUser();
  const state = session ? await getOnboardingState()
    : { live: false, business: null, checklist: [] as string[] };
  return (
    <>
      <h1 className="text-2xl font-semibold text-white">Your business details</h1>
      <p className="mt-2 text-slate-400">
        These details appear on your bills and tax papers. Get them right once,
        and you won&apos;t have to type them again.
      </p>
      <div className="mt-6">
        <BusinessDetailsForm
          initial={state.business}
          serverLive={state.live}
          signedIn={Boolean(session)}
          continueHref="/set-up-shop"
        />
      </div>
    </>
  );
}
