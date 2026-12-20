// Slice 14 (S-E11.18): email verification is owned by the identity
// provider (Keycloak / SSO adapter placeholder) at sign-in — the old
// any-6-digit demo code is removed. This step explains and continues
// to business setup; it never pretends a code was checked.
import { redirect } from 'next/navigation';

async function confirmCode(): Promise<void> {
  'use server';
  redirect('/business-details');
}

export default function VerifyPage() {
  return (
    <>
      <h1 className="text-2xl font-semibold text-white">Check your email</h1>
      <p className="mt-2 text-slate-400">
        Your admin email is verified by the identity provider when you
        sign in — Anaya does not send or check a code here.
      </p>

      <p className="mt-6 rounded-lg border border-amber-900 bg-amber-950/60 px-4 py-3 text-sm text-amber-200">
        Sign in with the same admin email you registered; the identity
        provider confirms it is yours. Continue to business setup now.
      </p>

      <form action={confirmCode} className="mt-6 space-y-4">
        <button
          type="submit"
          className="w-full rounded-lg bg-blue-600 px-4 py-3 font-medium text-white hover:bg-blue-500"
        >
          Continue to business setup
        </button>
      </form>

      <p className="mt-4 text-sm text-slate-400">
        No code arrives from Anaya — verification happens at sign-in.
      </p>
    </>
  );
}
