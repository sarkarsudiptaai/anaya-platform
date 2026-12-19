import { Suspense } from 'react';
import { redirect } from 'next/navigation';

import { getSessionUser } from '@/lib/auth';
import { landingPath } from '@/lib/session';

// Role landing (S-E11.1): cashier -> till, stock keeper -> stock,
// owner/manager -> their dashboards. No session -> login.
export default function AppHomePage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading…</p>}>
      <AppHomeRedirect />
    </Suspense>
  );
}

async function AppHomeRedirect() {
  const session = await getSessionUser();
  redirect(landingPath(session));
  return null;
}
