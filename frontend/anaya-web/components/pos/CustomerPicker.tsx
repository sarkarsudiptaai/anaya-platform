// Till customer picker (Slice 10 Part B, S-E13.5): phone lookup +
// quick-create with consent, attach/walk-in, points + udhaar shown.
// Offline: lookup only in the device pack (stale balances labelled with
// pack version/as-of); quick-create offline is refused honestly — no
// invented server customer id.
'use client';

import { useState } from 'react';

import {
  maskPhone, normalizePhone, pointsValueRupees, udhaarAvailable,
  type TillSummary,
} from '@/lib/customer-shared';
import {
  findPackCustomerByPhone, type PackCustomer,
} from '@/lib/master-pack';
import {
  attachCustomerAction, lookupCustomerAction, quickCreateCustomerAction,
  type TillMode,
} from './actions';
import type { TillSaleState } from '@/lib/pos-api';
import { formatInr } from './totals';

const inputClass =
  'w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btnSecondary =
  'rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:cursor-not-allowed disabled:opacity-40';

export type AttachedCustomer = {
  customerId: string;
  phone: string | null;
  summary: TillSummary | null;
  pack: PackCustomer | null;
};

export default function CustomerPicker({
  mode, offline, saleId, attached, packCustomers, packVersion,
  afterCompletion, onAttached, onState, onError,
}: {
  mode: TillMode;
  offline: boolean;
  saleId: string;
  attached: AttachedCustomer | null;
  packCustomers: PackCustomer[];
  packVersion: number | null;
  afterCompletion?: boolean;
  onAttached: (attached: AttachedCustomer | null) => void;
  onState: (state: TillSaleState) => void;
  onError: (error: string) => void;
}) {
  const [phone, setPhone] = useState('');
  const [name, setName] = useState('');
  const [consent, setConsent] = useState(false);
  const [notFound, setNotFound] = useState(false);
  const [busy, setBusy] = useState(false);

  async function attach(summary: TillSummary) {
    if (offline) {
      onAttached({ customerId: summary.customer.id, phone: summary.customer.phone, summary, pack: null });
      return;
    }
    setBusy(true);
    const result = await attachCustomerAction(
      mode, saleId, summary.customer.id, summary.customer.phone,
      afterCompletion ?? false);
    setBusy(false);
    if (!result.ok || !result.state) {
      onError(result.error ?? 'Could not attach the customer.');
      return;
    }
    onState(result.state);
    onAttached({ customerId: summary.customer.id, phone: summary.customer.phone, summary, pack: null });
    setNotFound(false);
  }

  async function lookup() {
    const normalized = normalizePhone(phone);
    if (!normalized) {
      onError('Enter a valid 10-digit mobile number.');
      return;
    }
    if (offline) {
      const pack = findPackCustomerByPhone(packCustomers, normalized);
      if (!pack) {
        onError('No customer with that number in the device pack. Sell walk-in, or reconnect to look up / create.');
        return;
      }
      onAttached({ customerId: pack.customerId, phone: pack.phone, summary: null, pack });
      return;
    }
    setBusy(true);
    const result = await lookupCustomerAction(mode, normalized);
    setBusy(false);
    if (!result.ok) {
      onError(result.error ?? 'Customer lookup failed.');
      return;
    }
    if (result.notFound || !result.summary) {
      setNotFound(true);
      return;
    }
    await attach(result.summary);
  }

  async function quickCreate() {
    setBusy(true);
    const result = await quickCreateCustomerAction(mode, {
      phone, fullName: name, marketingConsent: consent,
    });
    setBusy(false);
    if (!result.ok || !result.summary) {
      onError(result.error ?? 'Could not create the customer.');
      return;
    }
    await attach(result.summary);
  }

  async function walkIn() {
    if (offline) {
      onAttached(null);
      return;
    }
    setBusy(true);
    const result = await attachCustomerAction(mode, saleId, null, null);
    setBusy(false);
    if (!result.ok || !result.state) {
      onError(result.error ?? 'Could not clear the customer.');
      return;
    }
    onState(result.state);
    onAttached(null);
  }

  if (attached) {
    const summary = attached.summary;
    const pack = attached.pack;
    const points = summary?.loyaltyAccount?.pointsBalance ?? pack?.pointsBalance;
    const pointValue = summary?.pointValueRupees;
    return (
      <div className="rounded-lg border border-teal-500/40 bg-teal-500/5 px-3 py-2 text-sm">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <strong>
            {summary?.customer.fullName ?? pack?.fullName ?? 'Customer'}{' '}
            <span className="font-normal text-slate-400">
              {maskPhone(attached.phone)}
              {(summary?.loyaltyAccount?.tier ?? pack?.tier)
                ? ` · ${summary?.loyaltyAccount?.tier ?? pack?.tier}` : ''}
            </span>
          </strong>
          {!afterCompletion ? (
            <button type="button" className={btnSecondary} onClick={walkIn} disabled={busy}>
              Walk-in
            </button>
          ) : null}
        </div>
        <p className="mt-1 text-slate-300">
          {points !== undefined
            ? <>Points <strong>{points}</strong>
                {pointValue ? <> (worth {formatInr(pointsValueRupees(points, pointValue))})</> : null}
                {' · '}</>
            : null}
          {summary?.creditAccount
            ? <>Udhaar due {formatInr(summary.creditAccount.balanceDue)} of{' '}
                {formatInr(summary.creditAccount.creditLimit)} limit
                ({formatInr(udhaarAvailable(summary.creditAccount))} available)</>
            : pack
              ? <>Udhaar due {formatInr(pack.udhaarBalance)} of {formatInr(pack.udhaarLimit)} limit</>
              : 'No udhaar account'}
          {' · '}
          {(summary?.customer.marketingConsent ?? pack?.marketingConsent)
            ? 'Marketing consent: yes' : 'Marketing consent: no'}
        </p>
        {pack ? (
          <p className="mt-1 text-xs text-amber-200">
            Offline pack balances as of pack v{packVersion ?? pack.packVersion}
            {pack.snapshotAt ? ` (${new Date(pack.snapshotAt).toLocaleString('en-IN')})` : ''}
            {' '}— stale; credit/points settle on sync with conflict check.
          </p>
        ) : null}
      </div>
    );
  }

  return (
    <div className="rounded-lg border border-[#1e293b] px-3 py-2">
      <label htmlFor="till-customer-phone" className="mb-1 block text-sm font-medium text-slate-300">
        Customer mobile (walk-in if left blank)
      </label>
      <div className="flex gap-2">
        <input
          id="till-customer-phone" type="tel" inputMode="numeric"
          value={phone} onChange={(e) => { setPhone(e.target.value); setNotFound(false); }}
          onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); void lookup(); } }}
          placeholder="10-digit mobile number" className={inputClass} autoComplete="off"
        />
        <button type="button" className={btnSecondary} onClick={() => void lookup()}
          disabled={busy || !phone.trim()}>
          Find
        </button>
      </div>
      {notFound && !offline ? (
        <div className="mt-2 space-y-2">
          <p className="text-sm text-slate-300">New customer — quick-create:</p>
          <input type="text" value={name} onChange={(e) => setName(e.target.value)}
            placeholder="Name (optional)" className={inputClass} autoComplete="off" />
          <label className="flex items-center gap-2 text-sm text-slate-300">
            <input type="checkbox" checked={consent}
              onChange={(e) => setConsent(e.target.checked)} />
            Customer agrees to marketing messages (consent)
          </label>
          <button type="button" className={btnSecondary} onClick={() => void quickCreate()}
            disabled={busy}>
            Create & attach
          </button>
        </div>
      ) : null}
      {offline ? (
        <p className="mt-1 text-xs text-slate-500">
          Offline: customers come from the device pack only; new customers
          cannot be created until reconnected.
        </p>
      ) : null}
    </div>
  );
}
