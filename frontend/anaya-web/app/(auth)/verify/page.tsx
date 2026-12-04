// Check your email — DEMO STEP. No email service exists yet, so no code
// was actually sent and no code is checked. Any 6-digit code continues;
// this step is illustrative until real email verification lands.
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
        We sent a 6-digit code to your email. Type it here to prove the email is
        yours.
      </p>

      <p className="mt-6 rounded-lg border border-amber-900 bg-amber-950/60 px-4 py-3 text-sm text-amber-200">
        Demo step — no email service exists yet, so no code was actually sent. Enter
        any 6-digit code to continue; real email verification lands with the email
        service.
      </p>

      <form action={confirmCode} className="mt-6 space-y-4">
        <div>
          <label
            htmlFor="code"
            className="mb-1 block text-sm font-medium text-slate-300"
          >
            6-digit code
          </label>
          <input
            id="code"
            name="code"
            required
            inputMode="numeric"
            pattern="[0-9]{6}"
            maxLength={6}
            placeholder="123456"
            autoComplete="one-time-code"
            className="w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 tracking-[0.5em] text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none"
          />
        </div>
        <button
          type="submit"
          className="w-full rounded-lg bg-blue-600 px-4 py-3 font-medium text-white hover:bg-blue-500"
        >
          Confirm my email
        </button>
      </form>

      <p className="mt-4 text-sm text-slate-400">
        Didn&apos;t get it? Resend is not wired up yet — there is no email service
        to send from. Check your spam folder too, once real verification lands.
      </p>
    </>
  );
}
