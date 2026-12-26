// Production workbench: work orders + lifecycle, BOMs, work centres,
// capacity board (planned qty / working days are entered, not assumed),
// MRP, routing, subcontracting, costing. Per-section error states.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import {
  capacityBoardFor, listBoms, listWorkCentres, listWorkOrders,
} from '@/lib/engines-api';
import { ProductionClient } from '@/components/engines/EnginesClients';
import { getSessionUser } from '@/lib/auth';
import { sectionStateOf } from '@/lib/section-state';

export default function Page({
  searchParams,
}: {
  searchParams: Promise<{ plannedQty?: string; workingDays?: string }>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading…</p>}>
      <Content searchParams={searchParams} />
    </Suspense>
  );
}

async function Content({
  searchParams,
}: {
  searchParams: Promise<{ plannedQty?: string; workingDays?: string }>;
}) {
  await io();
  const sp = await searchParams;
  const plannedQty = sp.plannedQty ?? '';
  const workingDays = sp.workingDays ?? '';
  const session = await getSessionUser();
  const [workOrders, boms, workCentres, capacity] = await Promise.all([
    listWorkOrders(), listBoms(), listWorkCentres(),
    plannedQty && workingDays
      ? capacityBoardFor(Number(plannedQty), Number(workingDays))
      : Promise.resolve({ live: true, status: 200, kind: 'live' as const, data: [] }),
  ]);
  return (
    <div>
      <PageHeader title="Production — work orders, BOM, MRP, routing, subcontracting, costing" subtitle="Work-order lifecycle, BOM explosion, routing/WIP, capacity board, subcontracting legs (17.8 unconfirmed shape), cost variance from entered values." />
      <ProductionClient data={{
        capacity: capacity.data ?? [],
        plannedQty, workingDays,
        workOrders: workOrders.data?.items ?? [],
        boms: boms.data?.items ?? [],
        workCentres: workCentres.data?.items ?? [],
        permissions: session?.permissions ?? [],
        errors: {
          capacity: sectionStateOf(capacity),
          workOrders: sectionStateOf(workOrders),
          boms: sectionStateOf(boms),
          workCentres: sectionStateOf(workCentres),
        },
      }} />
    </div>
  );
}
