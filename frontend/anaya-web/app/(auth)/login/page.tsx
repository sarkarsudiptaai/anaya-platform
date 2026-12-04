// Log in — Server Component. There is no password field on purpose:
// Anaya stores no passwords. Sign-in happens at Keycloak; Identity
// exchanges the code for the platform token pair (see lib/auth.ts).
import Link from 'next/link';

import { buildKeycloakAuthorizeUrl } from '@/lib/auth';

export default function LoginPage() {
  const authorizeUrl = buildKeycloakAuthorizeUrl();

  return (
    <>
      <h1 className="text-2xl font-semibold text-white">Log in</h1>
      <p className="mt-2 text-slate-400">Welcome back. Log in to see your work.</p>

      <a
        href={authorizeUrl}
        className="mt-8 block rounded-lg bg-blue-600 px-4 py-3 text-center font-medium text-white hover:bg-blue-500"
      >
        Sign in with Keycloak
      </a>

      <p className="mt-4 text-sm text-slate-400">
        Anaya stores no passwords. Your password lives in Keycloak — Anaya never sees
        it. After you sign in there, you come straight back here.
      </p>

      <p className="mt-8 border-t border-[#1e2a45] pt-4 text-sm text-slate-400">
        New to Anaya?{' '}
        <Link href="/signup" className="font-medium text-blue-400 hover:text-blue-300">
          Start a free trial
        </Link>
      </p>
    </>
  );
}
