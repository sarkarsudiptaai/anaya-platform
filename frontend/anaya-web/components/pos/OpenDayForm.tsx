// Open-the-day form — shown inline on the till when no day session is
// open. Client component: useActionState keeps the error on the page
// (a second open on the same till is a 400, shown here, not a crash).
'use client';

import { useActionState } from 'react';

import Dashlet from '@/components/ui/Dashlet';
import { openDayForm, type TillMode } from './actions';
import { DEMO } from '@/lib/demo-data';

const inputClass =
  'w-full max-w-[420px] rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';

export default function OpenDayForm({ mode }: { mode: TillMode }) {
  const [state, formAction, isPending] = useActionState(
    openDayForm.bind(null, mode),
    { ok: true as boolean, error: undefined as string | undefined },
  );

  return (
    <Dashlet title="Open the day">
      <p className="text-sm text-slate-300">
        Before the first customer, open the till and count the cash.
      </p>
      <form action={formAction} className="mt-4 space-y-4">
        <div>
          <label htmlFor="opening-cash" className="mb-1 block text-sm font-medium text-slate-300">
            Opening cash
          </label>
          <input
            id="opening-cash"
            name="openingCash"
            type="number"
            min={0}
            step="1"
            required
            defaultValue={DEMO.openingCash}
            className={inputClass}
          />
          <p className="mt-1 text-xs text-slate-500">
            Count it and confirm it is all there. Till 1 — Cash, Card and
            UPI ready.
          </p>
        </div>
        {state.error ? (
          <p role="alert" className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
            {state.error}
          </p>
        ) : null}
        <button
          type="submit"
          disabled={isPending}
          className="rounded-lg bg-teal-500 px-4 py-2.5 font-semibold text-[#0b1220] hover:bg-teal-400 disabled:cursor-not-allowed disabled:opacity-40"
        >
          Open the till
        </button>
      </form>
    </Dashlet>
  );
}
