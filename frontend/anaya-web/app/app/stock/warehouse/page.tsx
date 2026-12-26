// Warehouse — minimal screen (route /app/stock/warehouse).
// Live only, no demo figures: 401 → login, 403/5xx/unreachable honest.
import { Suspense } from 'react';
import OperationsPanel from '@/components/operations/OperationsPanel';
import { redirect } from 'next/navigation';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import WarehouseClient from '@/components/stock/WarehouseClient';
import { getSkus, todayPeriod } from '@/lib/api';
import { getSessionUser } from '@/lib/auth';
import { getStoreDirectory } from '@/lib/store-directory';
import {
  getPicks, getStockTransfers, getStorageLocations, getWarehouses,
} from '@/lib/warehouse-api';

export default function WarehousePage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading warehouse…</p>}>
      <WarehouseContent />
    </Suspense>
  );
}

async function WarehouseContent() {
  await io();
  const [warehouses, locations, transfers, picks, stores, skus, session] =
    await Promise.all([
      getWarehouses(), getStorageLocations(), getStockTransfers(), getPicks(),
      getStoreDirectory().getStores(), getSkus(undefined, 1, 100), getSessionUser(),
    ]);
  const first = [warehouses, locations, transfers, picks].find((r) => !r.live);
  if (first?.kind === 'unauthenticated') redirect('/login');
  if (first && first.kind !== 'unreachable' && !warehouses.live) {
    return (
      <div>
        <PageHeader eyebrow="Stock" title="Warehouse"
          subtitle="Warehouses, locations, transfers and picks." />
        <div role="alert" className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
          {first.kind === 'forbidden'
            ? 'You do not have permission to view the warehouse (warehouse.read). Ask an administrator.'
            : `The warehouse service answered ${first.status}. No figures are shown. Try again, or ask for help if it stays.`}
        </div>
      </div>
    );
  }
  if (first?.kind === 'unreachable' && !warehouses.live) {
    return (
      <div>
        <PageHeader eyebrow="Stock" title="Warehouse"
          subtitle="Warehouses, locations, transfers and picks." />
        <div role="alert" className="rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200">
          The server is unreachable. This is not demo data and no warehouse
          figures are shown. Reconnect to use the warehouse screen.
        </div>
      </div>
    );
  }
  const loadErrors: string[] = [];
  if (!locations.live) loadErrors.push(`Locations could not be loaded (service answered ${locations.status}).`);
  if (!transfers.live) loadErrors.push(`Transfers could not be loaded (service answered ${transfers.status}).`);
  if (!picks.live) loadErrors.push(`Picks could not be loaded (service answered ${picks.status}).`);
  const canWrite = session?.permissions.includes('warehouse.write') ?? false;
  return (
    <div>
      <PageHeader eyebrow="Stock" title="Warehouse"
        subtitle="Warehouses, locations, transfers between stores, and picks." />
      <WarehouseClient
        canWrite={canWrite}
        warehouses={warehouses.data ?? []}
        locations={locations.data ?? []}
        transfers={transfers.data ?? []}
        picks={picks.data ?? []}
        stores={stores.map((s) => ({ id: s.id, name: s.name }))}
        skus={(skus.data?.items ?? []).map((x) => ({ id: x.id, name: x.name, skuCode: x.skuCode }))}
        defaultTransferNumber={`TR-${todayPeriod().replaceAll('-', '')}-${(transfers.data?.length ?? 0) + 1}`}
        loadErrors={loadErrors}
      />
      <OperationsPanel area="warehouse" permissions={session?.permissions ?? []} />
    </div>
  );
}
