// Device administration (pos.device.manage): create a device and show
// its one-time enrolment code exactly once, revoke, reissue enrolment,
// assign a price list. Rendered only for managers; server actions and
// POS re-check the permission on every call.
'use client';

import { useState } from 'react';
import { useRouter } from 'next/navigation';

import type { Device } from '@/lib/devices-api';
import {
  assignPriceListAction,
  createDeviceAction,
  reissueEnrolmentAction,
  revokeDeviceAction,
  type DeviceActionResult,
} from './actions';

export type StoreOption = {
  id: string;
  code: string;
  name: string;
  tills: { id: string; code: string; label: string }[];
};
export type PriceListOption = { id: string; code: string; name: string };

const inputClass =
  'min-h-[44px] w-full rounded-lg border border-panel-border bg-panel px-3 py-2 text-sm text-ink focus-visible:ring-2 focus-visible:ring-teal-400';
const buttonClass =
  'min-h-[44px] rounded-lg bg-accent px-4 py-2 text-sm font-bold text-on-accent disabled:opacity-50';
const smallButtonClass =
  'rounded-md border border-panel-border px-2 py-1 text-xs font-semibold text-ink-strong disabled:opacity-50';

export default function DeviceAdmin({
  devices,
  stores,
  priceLists,
  priceListsAvailable,
}: {
  devices: Device[];
  stores: StoreOption[];
  priceLists: PriceListOption[];
  /** False when Pricing could not be read (e.g. no pricing.read):
   * assignment then takes a price-list id typed/pasted by the admin. */
  priceListsAvailable: boolean;
}) {
  const router = useRouter();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [enrolment, setEnrolment] =
    useState<DeviceActionResult['enrolment']>(undefined);
  const [storeId, setStoreId] = useState(stores[0]?.id ?? '');
  const [confirmRevoke, setConfirmRevoke] = useState<string | null>(null);
  const [priceChoice, setPriceChoice] = useState<Record<string, string>>({});

  const tills = stores.find((s) => s.id === storeId)?.tills ?? [];

  async function run(
    action: () => Promise<DeviceActionResult>,
  ): Promise<boolean> {
    setBusy(true);
    setError(null);
    setNote(null);
    try {
      const result = await action();
      if (!result.ok) {
        setError(result.error ?? 'That did not go through — try again.');
        return false;
      }
      if (result.enrolment) setEnrolment(result.enrolment);
      if (result.note) setNote(result.note);
      router.refresh();
      return true;
    } catch {
      setError('That did not go through — try again.');
      return false;
    } finally {
      setBusy(false);
    }
  }

  function priceListField(name: string, defaultValue = '') {
    if (!priceListsAvailable) {
      return (
        <input
          name={name}
          defaultValue={defaultValue}
          placeholder="Price list id (optional)"
          className={inputClass}
        />
      );
    }
    return (
      <select name={name} defaultValue={defaultValue} className={inputClass}>
        <option value="">Store price list (no device override)</option>
        {priceLists.map((pl) => (
          <option key={pl.id} value={pl.id}>
            {pl.name} ({pl.code})
          </option>
        ))}
      </select>
    );
  }

  return (
    <section aria-labelledby="device-admin" className="mb-8">
      <h2 id="device-admin" className="text-lg font-semibold text-ink-strong">
        Device administration
      </h2>
      <p className="mt-1 text-sm text-muted">
        Create a till or handheld, then enrol it on the device with the
        one-time code. The code is shown once and cannot be recovered —
        reissue enrolment if it is lost.
      </p>

      {error ? (
        <p role="alert" className="mt-3 rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
          {error}
        </p>
      ) : null}
      {note ? (
        <p role="status" className="mt-3 rounded-lg border border-emerald-900 bg-emerald-950/60 px-4 py-3 text-sm text-emerald-200">
          {note}
        </p>
      ) : null}
      {enrolment ? (
        <div
          role="status"
          className="mt-3 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-100"
        >
          <p className="font-semibold">
            Enrolment code for {enrolment.deviceName} ({enrolment.deviceCode})
            — shown once only:
          </p>
          <p className="mt-2 flex flex-wrap items-center gap-3">
            <code className="rounded bg-black/40 px-3 py-1 font-mono text-base tracking-widest">
              {enrolment.code}
            </code>
            <button
              type="button"
              className={smallButtonClass}
              onClick={() => {
                void navigator.clipboard?.writeText(enrolment.code).catch(() => {});
              }}
            >
              Copy
            </button>
            <button
              type="button"
              className={smallButtonClass}
              onClick={() => setEnrolment(undefined)}
            >
              I have saved it — hide
            </button>
          </p>
          <p className="mt-2">
            Enter it on the device before{' '}
            {new Date(enrolment.expiresAt).toLocaleString('en-IN')}. Anyone
            with this code can enrol that device, so treat it like a key.
          </p>
        </div>
      ) : null}

      <form
        className="mt-4 grid grid-cols-1 gap-3 rounded-lg border border-panel-border bg-panel px-4 py-3 sm:grid-cols-2"
        action={async (form) => {
          await run(() =>
            createDeviceAction({
              storeId: String(form.get('storeId') ?? ''),
              tillId: String(form.get('tillId') ?? ''),
              deviceType: String(form.get('deviceType') ?? ''),
              code: String(form.get('code') ?? ''),
              name: String(form.get('name') ?? ''),
              priceListId: String(form.get('priceListId') ?? ''),
            }),
          );
        }}
      >
        <label className="text-sm">
          Store
          <select
            name="storeId"
            value={storeId}
            onChange={(e) => setStoreId(e.target.value)}
            required
            className={inputClass}
          >
            {stores.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name} ({s.code})
              </option>
            ))}
          </select>
        </label>
        <label className="text-sm">
          Till (optional)
          <select name="tillId" className={inputClass}>
            <option value="">No till</option>
            {tills.map((t) => (
              <option key={t.id} value={t.id}>
                {t.label} ({t.code})
              </option>
            ))}
          </select>
        </label>
        <label className="text-sm">
          Device type
          <select name="deviceType" required className={inputClass}>
            <option value="TILL">TILL</option>
            <option value="HANDHELD">HANDHELD</option>
          </select>
        </label>
        <label className="text-sm">
          Device code
          <input name="code" required className={inputClass} placeholder="e.g. TILL-03" />
        </label>
        <label className="text-sm">
          Name
          <input name="name" required className={inputClass} placeholder="e.g. Counter till 3" />
        </label>
        <label className="text-sm">
          Price list
          {priceListField('priceListId')}
        </label>
        {!priceListsAvailable ? (
          <p className="text-sm text-muted sm:col-span-2">
            Price lists could not be loaded (pricing.read), so a price
            list can only be set by pasting its id. Leave blank to use the
            store price list.
          </p>
        ) : null}
        <div className="sm:col-span-2">
          <button type="submit" disabled={busy} className={buttonClass}>
            Create device &amp; show enrolment code
          </button>
        </div>
      </form>

      {devices.length > 0 ? (
        <div className="mt-4 overflow-x-auto rounded-lg border border-panel-border bg-panel">
          <table className="w-full text-left text-sm">
            <thead>
              <tr className="border-b border-panel-border text-muted">
                <th className="px-4 py-2 font-semibold">Device</th>
                <th className="px-4 py-2 font-semibold">Status</th>
                <th className="px-4 py-2 font-semibold">Price list</th>
                <th className="px-4 py-2 font-semibold">Actions</th>
              </tr>
            </thead>
            <tbody>
              {devices.map((device) => (
                <tr key={device.id} className="border-b border-panel-border last:border-0">
                  <td className="px-4 py-2">
                    <div className="font-semibold text-ink-strong">{device.name}</div>
                    <div className="text-xs text-muted">
                      {device.code} · {device.deviceType}
                    </div>
                  </td>
                  <td className="px-4 py-2">{device.status}</td>
                  <td className="px-4 py-2">
                    <div className="flex flex-wrap items-center gap-2">
                      <label className="min-w-[180px] text-xs">
                        <span className="sr-only">
                          Price list for {device.name}
                        </span>
                        {priceListsAvailable ? (
                          <select
                            value={priceChoice[device.id] ?? device.priceListId ?? ''}
                            onChange={(e) =>
                              setPriceChoice((prev) => ({
                                ...prev,
                                [device.id]: e.target.value,
                              }))
                            }
                            className="min-h-[36px] w-full rounded-md border border-panel-border bg-panel px-2 py-1 text-sm text-ink"
                          >
                            <option value="">Store price list</option>
                            {priceLists.map((pl) => (
                              <option key={pl.id} value={pl.id}>
                                {pl.name} ({pl.code})
                              </option>
                            ))}
                          </select>
                        ) : (
                          <input
                            value={priceChoice[device.id] ?? device.priceListId ?? ''}
                            onChange={(e) =>
                              setPriceChoice((prev) => ({
                                ...prev,
                                [device.id]: e.target.value,
                              }))
                            }
                            placeholder="Price list id"
                            className="min-h-[36px] w-full rounded-md border border-panel-border bg-panel px-2 py-1 text-sm text-ink"
                          />
                        )}
                      </label>
                      <button
                        type="button"
                        disabled={busy}
                        className={smallButtonClass}
                        onClick={() =>
                          run(() =>
                            assignPriceListAction(
                              device.id,
                              priceChoice[device.id] ?? device.priceListId ?? '',
                            ),
                          )
                        }
                      >
                        Assign
                      </button>
                    </div>
                  </td>
                  <td className="px-4 py-2">
                    <div className="flex flex-wrap gap-2">
                      {device.status !== 'REVOKED' ? (
                        <button
                          type="button"
                          disabled={busy}
                          className={smallButtonClass}
                          onClick={() => run(() => reissueEnrolmentAction(device.id))}
                        >
                          Reissue enrolment
                        </button>
                      ) : null}
                      {device.status !== 'REVOKED' ? (
                        confirmRevoke === device.id ? (
                          <>
                            <button
                              type="button"
                              disabled={busy}
                              className={smallButtonClass}
                              onClick={async () => {
                                const ok = await run(() =>
                                  revokeDeviceAction(device.id, ''),
                                );
                                if (ok) setConfirmRevoke(null);
                              }}
                            >
                              Confirm revoke
                            </button>
                            <button
                              type="button"
                              className={smallButtonClass}
                              onClick={() => setConfirmRevoke(null)}
                            >
                              Keep
                            </button>
                          </>
                        ) : (
                          <button
                            type="button"
                            disabled={busy}
                            className={smallButtonClass}
                            onClick={() => setConfirmRevoke(device.id)}
                          >
                            Revoke
                          </button>
                        )
                      ) : null}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : null}
    </section>
  );
}
