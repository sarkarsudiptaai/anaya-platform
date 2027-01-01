'use client';

// Admin web-driven client setup: storefront on/off + store, connection
// test, client minimum versions. Device enrolment (WPF/Android) is the
// DeviceAdmin section rendered below this by the page. Short steps,
// form visible — no .env.local editing, no secrets.
import { useState, useTransition } from 'react';

import {
  isBelowMinVersion,
  type ClientVersions, type StorefrontClientConfig,
} from '@/lib/clients-shared';
import {
  saveStorefrontAction, saveVersionsAction, testConnectionAction,
  type ClientsResult,
} from './actions';

const input = 'min-h-[44px] w-full rounded-lg border border-panel-border bg-panel px-3 py-2 text-sm text-ink';
const btn = 'min-h-[44px] rounded-lg bg-accent px-4 py-2 text-sm font-bold text-on-accent disabled:opacity-50';
const sec = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const head = 'mb-1 text-base font-semibold text-ink-strong';

export type DeviceVersionRow = {
  id: string; name: string; code: string;
  deviceType: string; status: string; appVersion: string | null;
};

export default function ClientsClient({
  storefront, versions, stores, tenantId, gatewayUrl, canWrite, devices,
}: {
  storefront: StorefrontClientConfig;
  versions: ClientVersions;
  stores: { id: string; code: string; name: string }[];
  tenantId: string;
  gatewayUrl: string;
  canWrite: boolean;
  devices: DeviceVersionRow[];
}) {
  const [sf, setSf] = useState(storefront);
  const [v, setV] = useState(versions);
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const [pending, start] = useTransition();

  const run = (fn: () => Promise<ClientsResult>, okMsg: string) => {
    setMsg(null); setErr(null);
    start(async () => {
      const r = await fn();
      if (r.ok) setMsg(okMsg); else setErr(r.error ?? 'Failed.');
    });
  };
  const test = () => {
    setMsg(null); setErr(null);
    start(async () => {
      const r = await testConnectionAction(sf.storeId);
      if (r.ok) setMsg(r.message); else setErr(r.message);
    });
  };

  return (
    <div>
      {msg ? <p role="status" className="mb-4 rounded-lg border border-emerald-500/40 p-3 text-sm text-emerald-300">{msg}</p> : null}
      {err ? <p role="alert" className="mb-4 rounded-lg border border-red-500/40 p-3 text-sm text-red-300">{err}</p> : null}
      {!canWrite ? (
        <p className="mb-4 text-sm text-slate-400">
          Read-only — saving needs platform.config.manage.
        </p>
      ) : null}

      <section className={sec}>
        <h2 className={head}>1 · Storefront (customer web shop)</h2>
        <p className="mb-3 text-sm text-slate-400">
          Pick the store, switch on, save. The storefront finds this
          automatically — no file editing.
        </p>
        <div className="grid gap-3 sm:grid-cols-2">
          <label className="flex flex-col gap-1 text-sm">Store
            <select className={input} value={sf.storeId} disabled={!canWrite}
              onChange={(e) => setSf({ ...sf, storeId: e.target.value })}>
              <option value="">— pick a store —</option>
              {stores.map((s) => (
                <option key={s.id} value={s.id}>{s.name} ({s.code})</option>
              ))}
            </select>
          </label>
          <label className="flex flex-col gap-1 text-sm">Shop name shown to customers
            <input className={input} value={sf.storeName} disabled={!canWrite}
              placeholder="Anaya Living"
              onChange={(e) => setSf({ ...sf, storeName: e.target.value })} />
          </label>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={sf.enabled} disabled={!canWrite}
              onChange={(e) => setSf({ ...sf, enabled: e.target.checked })} />
            Storefront enabled
          </label>
          <p className="text-sm text-slate-400">
            Tenant <span className="font-mono text-xs">{tenantId || '—'}</span>
            <br />Gateway <span className="font-mono text-xs">{gatewayUrl}</span>
          </p>
        </div>
        <div className="mt-3 flex flex-wrap gap-2">
          <button type="button" className={btn} disabled={!canWrite || pending}
            onClick={() => run(() => saveStorefrontAction(sf), 'Storefront setup saved.')}>
            Save storefront setup
          </button>
          <button type="button" disabled={pending}
            className="min-h-[44px] rounded-lg border border-panel-border px-4 py-2 text-sm font-semibold text-ink-strong disabled:opacity-50"
            onClick={test}>
            Test connection
          </button>
        </div>
      </section>

      <section className={sec}>
        <h2 className={head}>2 · Client versions</h2>
        <p className="mb-3 text-sm text-slate-400">
          Minimum app version for the WPF till and Android handheld.
          Blank = no minimum. Devices below it are flagged here.
        </p>
        <div className="grid gap-3 sm:grid-cols-2">
          <label className="flex flex-col gap-1 text-sm">WPF POS minimum
            <input className={input} value={v.wpfMinVersion} disabled={!canWrite}
              placeholder="0.5.0"
              onChange={(e) => setV({ ...v, wpfMinVersion: e.target.value })} />
          </label>
          <label className="flex flex-col gap-1 text-sm">Android handheld minimum
            <input className={input} value={v.androidMinVersion} disabled={!canWrite}
              placeholder="0.5.0"
              onChange={(e) => setV({ ...v, androidMinVersion: e.target.value })} />
          </label>
        </div>
        <button type="button" className={`${btn} mt-3`} disabled={!canWrite || pending}
          onClick={() => run(() => saveVersionsAction(v), 'Client versions saved.')}>
          Save versions
        </button>
        {devices.length > 0 ? (
          <ul className="mt-3 divide-y divide-slate-800 text-sm">
            {devices.map((d) => {
              const min = d.deviceType === 'HANDHELD' ? v.androidMinVersion : v.wpfMinVersion;
              const below = isBelowMinVersion(d.appVersion, min);
              return (
                <li key={d.id} className="flex flex-wrap justify-between gap-2 py-2">
                  <span>{d.name} <span className="text-slate-400">({d.code} · {d.deviceType} · {d.status})</span></span>
                  <span className={below ? 'font-semibold text-amber-300' : 'text-slate-400'}>
                    {d.appVersion ? `v${d.appVersion}` : 'version unknown'}
                    {below ? ` — below minimum v${min}, update` : ''}
                  </span>
                </li>
              );
            })}
          </ul>
        ) : (
          <p className="mt-3 text-sm text-slate-400">No devices enrolled yet — step 3 below.</p>
        )}
      </section>

      <h2 className={head}>3 · Enrol WPF POS / Android handheld</h2>
      <p className="mb-3 text-sm text-slate-400">
        Create the device, copy its one-time code into the app, done.
        Revoke or reissue any time; price list per device.
      </p>
    </div>
  );
}
