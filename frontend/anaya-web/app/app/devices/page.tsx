// Tills & devices — fleet health (route /app/devices, Slice 4 S-E3.4).
// Head office sees every enrolled till/handheld: online, price-book
// version acked vs latest, stale flag, offline queue depth/age/value,
// last closed day (Z), printer, and Slice 5 ingestion truth (rejected /
// open conflicts from the server ledger; device-reported queue labelled
// as such). Demo rows only on explicit opt-in (S-E5.13). Device admin
// (create/revoke/reissue/price-list) renders for pos.device.manage.
import { Suspense } from 'react';
import { io } from 'next/cache';

import DeviceAdmin from '@/components/devices/DeviceAdmin';
import PageHeader from '@/components/ui/PageHeader';
import { getSessionUser } from '@/lib/auth';
import { config } from '@/lib/config';
import {
  getFleet,
  queueAgeLabel,
  syncLabel,
  type DeviceHealth,
} from '@/lib/devices-api';
import { listPriceLists } from '@/lib/pricing-api';
import { hasPermission } from '@/lib/session';
import { getStoreDirectory } from '@/lib/store-directory';

const DEMO_FLEET: DeviceHealth[] = [
  {
    device: {
      id: 'demo-till-1', storeId: 'demo-store', tillId: 'demo-till',
      deviceType: 'TILL', code: 'TILL-01', name: 'Counter till',
      status: 'ACTIVE', priceListId: null, appVersion: '1.0.0',
      platform: 'web', lastSeenAt: new Date().toISOString(),
      ackedPackVersion: 42, ackedAt: new Date().toISOString(),
      queueDepth: 0, oldestQueuedAt: null, queuedValue: 0,
      printerStatus: 'OK',
    },
    isOnline: true, latestPackVersion: 42, syncLagVersions: 0,
    isStale: false, lastClosedDayAt: null, effectivePriceListId: null,
  },
];

function Pill({ tone, children }: { tone: 'green' | 'amber' | 'red' | 'slate'; children: string }) {
  const tones = {
    green: 'border-emerald-500 bg-emerald-500/10 text-emerald-300',
    amber: 'border-amber-500 bg-amber-500/10 text-amber-300',
    red: 'border-red-500 bg-red-500/10 text-red-300',
    slate: 'border-slate-500 bg-slate-500/10 text-slate-300',
  } as const;
  return (
    <span className={`inline-block rounded-full border px-2 py-0.5 text-xs font-semibold ${tones[tone]}`}>
      {children}
    </span>
  );
}

async function FleetContent() {
  await io();
  const session = await getSessionUser();
  const canManage = hasPermission(session, 'pos.device.manage');
  const directory = getStoreDirectory();
  const [result, stores, priceLists] = await Promise.all([
    getFleet(),
    directory.getStores(),
    canManage ? listPriceLists() : Promise.resolve(null),
  ]);
  const storeOptions = await Promise.all(
    stores.map(async (store) => ({
      ...store,
      tills: (await directory.getTills(store.id)).map((t) => ({
        id: t.id,
        code: t.code,
        label: t.label,
      })),
    })),
  );
  const demo = result.kind === 'unreachable' && config.demoOptIn;
  const rows = demo ? DEMO_FLEET : (result.data ?? []);
  return (
    <>
      {demo ? (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          DEMO DATA — explicit demo mode (ANAYA_DEMO=1)
        </div>
      ) : null}
      {!demo && !result.ok ? (
        <p role="alert" className="mb-4 rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
          {result.kind === 'unreachable'
            ? 'The server is unreachable — fleet state is unknown, not empty. No demo figures are shown.'
            : result.kind === 'forbidden'
              ? 'You do not have permission to view the fleet (pos.device.read).'
              : `Fleet could not be loaded (status ${result.status}). Check that POS is running.`}
        </p>
      ) : null}
      {canManage && !demo ? (
        <DeviceAdmin
          devices={rows.map((row) => row.device)}
          stores={storeOptions}
          priceLists={(priceLists?.data ?? []).map((pl) => ({
            id: pl.id,
            code: pl.code,
            name: pl.name,
          }))}
          priceListsAvailable={priceLists?.live ?? false}
        />
      ) : null}
      <div className="overflow-x-auto">
        <table className="w-full text-left text-sm">
          <thead>
            <tr className="border-b border-slate-700 text-slate-400">
              <th className="py-2 pr-3">Device</th>
              <th className="py-2 pr-3">State</th>
              <th className="py-2 pr-3">Master sync</th>
              <th className="py-2 pr-3">Ingestion (server) · device queue</th>
              <th className="py-2 pr-3">Last seen</th>
              <th className="py-2 pr-3">Last Z</th>
              <th className="py-2">Printer</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => {
              const age = queueAgeLabel(row.device.oldestQueuedAt);
              return (
                <tr key={row.device.id} className="border-b border-slate-800">
                  <td className="py-2 pr-3">
                    <div className="font-semibold">{row.device.name}</div>
                    <div className="text-xs text-slate-400">
                      {row.device.code} · {row.device.deviceType}
                      {row.device.appVersion ? ` · v${row.device.appVersion}` : ''}
                    </div>
                  </td>
                  <td className="py-2 pr-3">
                    {row.device.status !== 'ACTIVE' ? (
                      <Pill tone={row.device.status === 'REVOKED' ? 'red' : 'amber'}>
                        {row.device.status}
                      </Pill>
                    ) : row.isOnline ? (
                      <Pill tone="green">Online</Pill>
                    ) : (
                      <Pill tone="slate">Offline</Pill>
                    )}
                  </td>
                  <td className="py-2 pr-3">
                    <Pill tone={row.isStale ? 'red' : row.syncLagVersions > 0 ? 'amber' : 'green'}>
                      {syncLabel(row)}
                    </Pill>
                  </td>
                  <td className="py-2 pr-3">
                    <div>
                      {(row.ingestionRejectedCount ?? 0) > 0
                        || (row.openConflictCount ?? 0) > 0
                        ? `${row.ingestionRejectedCount ?? 0} rejected · ${row.openConflictCount ?? 0} conflicts · ₹${(row.ingestionPendingValue ?? 0).toLocaleString('en-IN')}`
                        : 'No rejected/conflict documents'}
                    </div>
                    <div className="text-xs text-slate-400">
                      device reports:{' '}
                      {row.device.queueDepth > 0
                        ? `${row.device.queueDepth} docs · ₹${row.device.queuedValue.toLocaleString('en-IN')}${age ? ` · oldest ${age}` : ''}`
                        : 'empty'}
                      {row.device.lastIngestedSequence
                        ? ` · ingested to #${row.device.lastIngestedSequence}`
                        : ''}
                    </div>
                  </td>
                  <td className="py-2 pr-3">
                    {row.device.lastSeenAt
                      ? new Date(row.device.lastSeenAt).toLocaleString('en-IN')
                      : 'Never'}
                  </td>
                  <td className="py-2 pr-3">
                    {row.lastClosedDayAt
                      ? new Date(row.lastClosedDayAt).toLocaleString('en-IN')
                      : '—'}
                  </td>
                  <td className="py-2">{row.device.printerStatus ?? '—'}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
        {rows.length === 0 && result.ok ? (
          <p className="py-4 text-sm text-slate-400">
            No devices enrolled yet. Create a device, then enrol it with its
            one-time code.
          </p>
        ) : null}
      </div>
    </>
  );
}

export default function DevicesPage() {
  return (
    <>
      <PageHeader
        eyebrow="Store operations"
        title="Tills & devices"
        subtitle="Every enrolled till and handheld: online state, price-book sync, offline queue and printer health."
      />
      <Suspense fallback={<p className="text-sm text-slate-400">Loading fleet…</p>}>
        <FleetContent />
      </Suspense>
    </>
  );
}
