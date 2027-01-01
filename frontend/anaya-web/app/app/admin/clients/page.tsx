// Clients setup — Admin web-driven (2027-01-01): storefront config,
// connection test, client versions, WPF/Android enrolment. No manual
// .env.local tenant/store editing; config is audited platform settings.
import { Suspense } from 'react';
import { io } from 'next/cache';

import ClientsClient from '@/components/clients/ClientsClient';
import DeviceAdmin from '@/components/devices/DeviceAdmin';
import PageHeader from '@/components/ui/PageHeader';
import { getSessionUser } from '@/lib/auth';
import { getClientsState } from '@/lib/clients-api';
import { config } from '@/lib/config';
import { getFleet } from '@/lib/devices-api';
import { listStores } from '@/lib/identity-api';
import { listPriceLists } from '@/lib/pricing-api';
import { hasPermission } from '@/lib/session';
import { getStoreDirectory } from '@/lib/store-directory';

export default function Page() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading clients setup…</p>}>
      <Content />
    </Suspense>
  );
}

async function Content() {
  await io();
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  const canManageDevices = hasPermission(session, 'pos.device.manage');
  const directory = getStoreDirectory();
  const [state, stores, fleet, priceLists, directoryStores] = await Promise.all([
    getClientsState(),
    listStores(),
    getFleet(),
    canManageDevices ? listPriceLists() : Promise.resolve(null),
    directory.getStores(),
  ]);
  const storeOptions = await Promise.all(
    directoryStores.map(async (store) => ({
      ...store,
      tills: (await directory.getTills(store.id)).map((t) => ({
        id: t.id, code: t.code, label: t.label,
      })),
    })),
  );
  const devices = (fleet.data ?? []).map((row) => row.device);
  return (
    <div>
      <PageHeader
        title="Clients setup"
        subtitle="Storefront, WPF POS till and Android handheld — set up from Admin, no file editing."
      />
      {!state.live ? (
        <p role="alert" className="mb-4 rounded-lg border border-red-500/40 p-3 text-sm">
          Client settings could not be loaded ({state.kind}) — check services
          and platform.config.read permission. Nothing is shown from demo data.
        </p>
      ) : null}
      <ClientsClient
        storefront={state.storefront}
        versions={state.versions}
        stores={(stores.data?.items ?? []).map((s) => ({
          id: s.id, code: s.code, name: s.name,
        }))}
        tenantId={session?.tenantId ?? ''}
        gatewayUrl={config.gatewayUrl}
        canWrite={permissions.includes('platform.config.manage')}
        devices={devices.map((d) => ({
          id: d.id, name: d.name, code: d.code,
          deviceType: d.deviceType, status: d.status, appVersion: d.appVersion,
        }))}
      />
      {canManageDevices ? (
        <DeviceAdmin
          devices={devices}
          stores={storeOptions}
          priceLists={(priceLists?.data ?? []).map((pl) => ({
            id: pl.id, code: pl.code, name: pl.name,
          }))}
          priceListsAvailable={priceLists?.live ?? false}
        />
      ) : (
        <p className="text-sm text-slate-400">
          Device enrolment needs pos.device.manage permission.
        </p>
      )}
    </div>
  );
}
