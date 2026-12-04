// Step 1 — find the original bill by invoice number.
'use client';

import { useState } from 'react';

import { lookupBillAction } from './actions';
import type { SaleWithLines } from '@/lib/returns-api';

const inputClass =
  'w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';

export default function BillLookup({
  backendReachable,
  onFound,
}: {
  /** False when the page probe could not reach the services at all. */
  backendReachable: boolean;
  onFound: (sale: SaleWithLines, demo: boolean) => void;
}) {
  const [invoice, setInvoice] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function find(): Promise<void> {
    setError(null);
    setBusy(true);
    try {
      const result = await lookupBillAction(invoice);
      if (!result.ok || !result.sale) {
        setError(result.error ?? 'That bill could not be found.');
        return;
      }
      onFound(result.sale, result.demo ?? false);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div>
      <p className="text-sm text-slate-400">
        Ask for the bill number. The bill shows what was bought, at the price
        that was charged.
      </p>
      {!backendReachable ? (
        <p className="mt-3 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          The services cannot be reached, so only the demo bill INV-1001 is
          available right now.
        </p>
      ) : null}
      <form
        className="mt-4 flex max-w-xl gap-2"
        onSubmit={(event) => {
          event.preventDefault();
          void find();
        }}
      >
        <label htmlFor="invoice" className="sr-only">
          Bill number
        </label>
        <input
          id="invoice"
          value={invoice}
          onChange={(event) => setInvoice(event.target.value)}
          placeholder="INV-1001"
          autoComplete="off"
          className={inputClass}
        />
        <button
          type="submit"
          disabled={busy || invoice.trim() === ''}
          className="shrink-0 rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
        >
          {busy ? 'Finding…' : 'Find the bill'}
        </button>
      </form>
      {error ? (
        <p
          role="alert"
          className="mt-3 max-w-xl rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200"
        >
          {error}
        </p>
      ) : null}
    </div>
  );
}
