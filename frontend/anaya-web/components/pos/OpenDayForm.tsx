// Open-the-day form — shown inline on the till when no day session is
// open. Client component: useActionState keeps the error on the page
// (a second open on the same till is a 400, shown here, not a crash).
// The store + till come from the store directory (config/stores.json) —
// when the shops/tills master service lands, only that directory changes.
'use client';

import { useActionState, useState } from 'react';

import Dashlet from '@/components/ui/Dashlet';
import { openDayForm, type TillMode } from './actions';
import { DEMO } from '@/lib/demo-data';

const inputClass =
  'w-full max-w-[420px] rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';

export type StoreOption = {
  id: string;
  code: string;
  name: string;
  tills: { id: string; code: string; label: string }[];
};

export default function OpenDayForm({
  mode,
  stores,
}: {
  mode: TillMode;
  stores: StoreOption[];
}) {
  const [state, formAction, isPending] = useActionState(
    openDayForm.bind(null, mode),
    { ok: true as boolean, error: undefined as string | undefined },
  );
  const [storeId, setStoreId] = useState(stores[0]?.id ?? '');
  const store = stores.find((s) => s.id === storeId) ?? stores[0];
  const tills = store?.tills ?? [];

  return (
    <Dashlet title="Open the day">
      <p className="text-sm text-slate-300">
        Before the first customer, open the till and count the cash.
      </p>
      <form action={formAction} className="mt-4 space-y-4">
        <div>
          <label htmlFor="open-store" className="mb-1 block text-sm font-medium text-slate-300">
            Shop
          </label>
          <select
            id="open-store"
            name="storeId"
            value={storeId}
            onChange={(e) => setStoreId(e.target.value)}
            className={inputClass}
          >
            {stores.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name}
              </option>
            ))}
          </select>
        </div>
        <div>
          <label htmlFor="open-till" className="mb-1 block text-sm font-medium text-slate-300">
            Till
          </label>
          <select id="open-till" name="tillId" className={inputClass} key={storeId}>
            {tills.map((t) => (
              <option key={t.id} value={t.id}>
                {t.label}
              </option>
            ))}
          </select>
        </div>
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
            defaultValue={mode === 'demo' ? DEMO.openingCash : undefined}
            placeholder={mode === 'demo' ? undefined : 'Count the cash in the till'}
            className={inputClass}
          />
          <p className="mt-1 text-xs text-slate-500">
            Count it and confirm it is all there.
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
