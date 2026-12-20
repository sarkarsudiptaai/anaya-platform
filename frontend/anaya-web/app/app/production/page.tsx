// Slice 13 Wave D workbench (consolidated), live through the Gateway;
// honest unreachable/forbidden state, no demo figures.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import { capacityBoard } from '@/lib/engines-api';
import { ProductionClient } from '@/components/engines/EnginesClients';
import { getSessionUser } from '@/lib/auth';

export default function Page() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading…</p>}>
      <Content />
    </Suspense>
  );
}

async function Content() {
  await io();
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  const capacity = await capacityBoard();
  const live = capacity.live;
  return (
    <div>
      <PageHeader title="Production — MRP, routing, subcontracting, costing" subtitle="BOM explosion, routing/WIP, capacity board, subcontracting legs (17.8 unconfirmed shape), cost variance." />
      {!live && (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          Backend unreachable or permission missing — no figures shown rather than demo values.
        </div>
      )}
      <ProductionClient data={{ capacity: capacity.data ?? [], permissions }} />
    </div>
  );
}
