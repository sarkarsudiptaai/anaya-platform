// Create your account — tenant signup through the Gateway
// (POST /identity/api/tenants, anonymous). On success the tenant starts
// on TRIAL and the flow moves to /verify. On failure the page shows an
// honest error — success is never faked.
//
// No password is asked for: the admin signs in through Keycloak afterwards
// (see KEYCLOAK_SETUP.md Step 5 — the Keycloak user's email must match
// the admin email given here).
import Link from 'next/link';
import { redirect } from 'next/navigation';
import { Suspense } from 'react';

import { gatewayJson } from '@/lib/gateway';

const ERRORS: Record<string, string> = {
  missing: 'Fill in every required field and try again.',
  unreachable:
    'Could not reach the Anaya services. Make sure the Gateway is running and try again.',
  taken: 'That shop code or web address name is already in use. Pick another one.',
  failed:
    'Your shop could not be created. Try again — if it keeps failing, check the Identity service.',
};

function field(formData: FormData, name: string): string {
  const value = formData.get(name);
  return typeof value === 'string' ? value.trim() : '';
}

async function createTenant(formData: FormData): Promise<void> {
  'use server';
  const code = field(formData, 'code').toUpperCase();
  const name = field(formData, 'name');
  const subdomain = field(formData, 'subdomain').toLowerCase();
  const legalName = field(formData, 'legalName');
  const gstin = field(formData, 'gstin');
  const pan = field(formData, 'pan');
  const adminEmail = field(formData, 'adminEmail');
  const adminFullName = field(formData, 'adminFullName');

  if (!code || !name || !subdomain || !legalName || !adminEmail || !adminFullName) {
    redirect('/signup?error=missing');
  }
  if (!adminEmail.includes('@')) {
    redirect('/signup?error=missing');
  }

  const result = await gatewayJson<unknown>('/identity/api/tenants', {
    method: 'POST',
    body: JSON.stringify({
      code,
      name,
      subdomain,
      legalName,
      gstin: gstin || null,
      pan: pan || null,
      adminEmail,
      adminFullName,
    }),
  });

  if (!result.ok) {
    if (result.status === 0) redirect('/signup?error=unreachable');
    if (result.status === 409) redirect('/signup?error=taken');
    redirect('/signup?error=failed');
  }
  redirect('/verify');
}

const inputClass =
  'w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const labelClass = 'mb-1 block text-sm font-medium text-slate-300';

// The ?error= message depends on the URL, so it reads searchParams inside a
// Suspense boundary — the rest of the page stays statically prerenderable.
async function ErrorMessage({
  searchParams,
}: {
  searchParams: Promise<{ error?: string }>;
}) {
  const { error } = await searchParams;
  const errorMessage = error ? (ERRORS[error] ?? ERRORS.failed) : null;
  if (!errorMessage) return null;
  return (
    <p role="alert" className="mt-6 rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
      {errorMessage}
    </p>
  );
}

export default function SignupPage({
  searchParams,
}: {
  searchParams: Promise<{ error?: string }>;
}) {
  return (
    <>
      <h1 className="text-2xl font-semibold text-white">Create your account</h1>
      <p className="mt-2 text-slate-400">
        Tell us about your shop. This takes about two minutes. Your shop starts on a
        free trial.
      </p>

      <Suspense fallback={null}>
        <ErrorMessage searchParams={searchParams} />
      </Suspense>

      <form action={createTenant} className="mt-6 space-y-4">
        <div>
          <label htmlFor="code" className={labelClass}>
            Shop code
          </label>
          <input id="code" name="code" required placeholder="ANAYA" className={inputClass} />
          <p className="mt-1 text-xs text-slate-500">A short code for your shop.</p>
        </div>
        <div>
          <label htmlFor="name" className={labelClass}>
            Shop or business name
          </label>
          <input id="name" name="name" required placeholder="Anaya Living" className={inputClass} />
        </div>
        <div>
          <label htmlFor="subdomain" className={labelClass}>
            Web address name
          </label>
          <input
            id="subdomain"
            name="subdomain"
            required
            placeholder="anaya"
            className={inputClass}
          />
          <p className="mt-1 text-xs text-slate-500">Your shop&apos;s address name.</p>
        </div>
        <div>
          <label htmlFor="legalName" className={labelClass}>
            Legal business name
          </label>
          <input
            id="legalName"
            name="legalName"
            required
            placeholder="Anaya Living Pvt Ltd"
            className={inputClass}
          />
        </div>
        <div>
          <label htmlFor="gstin" className={labelClass}>
            GSTIN <span className="font-normal text-slate-500">(optional)</span>
          </label>
          <input id="gstin" name="gstin" placeholder="GSTIN" className={inputClass} />
        </div>
        <div>
          <label htmlFor="pan" className={labelClass}>
            PAN <span className="font-normal text-slate-500">(optional)</span>
          </label>
          <input id="pan" name="pan" placeholder="PAN" className={inputClass} />
        </div>
        <div>
          <label htmlFor="adminFullName" className={labelClass}>
            Your name
          </label>
          <input
            id="adminFullName"
            name="adminFullName"
            required
            placeholder="Anaya Admin"
            className={inputClass}
          />
        </div>
        <div>
          <label htmlFor="adminEmail" className={labelClass}>
            Your email
          </label>
          <input
            id="adminEmail"
            name="adminEmail"
            type="email"
            required
            placeholder="admin@anaya.example"
            className={inputClass}
          />
          <p className="mt-1 text-xs text-slate-500">
            This email is how your Keycloak sign-in links to your shop.
          </p>
        </div>

        <button
          type="submit"
          className="w-full rounded-lg bg-blue-600 px-4 py-3 font-medium text-white hover:bg-blue-500"
        >
          Create my account
        </button>
      </form>

      <p className="mt-4 text-sm text-slate-400">
        No password here — you sign in through Keycloak after your shop is created.
        Anaya never stores passwords.
      </p>
      <p className="mt-2 text-sm text-slate-400">
        By continuing you agree to the trial terms. No card is needed for the trial.
      </p>
      <p className="mt-6 border-t border-[#1e2a45] pt-4 text-sm text-slate-400">
        Already have an account?{' '}
        <Link href="/login" className="font-medium text-blue-400 hover:text-blue-300">
          Log in
        </Link>
      </p>
    </>
  );
}
