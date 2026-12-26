// Integration admin: dispatcher, adapters, systems/webhooks CRUD,
// deliveries with status filter (incl. RETRYING/DEAD_LETTER) + pagination.
// Per-section error states; no demo data.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import {
  adapterCatalog, healthSummary, listDeliveriesPaged, listSystems, listWebhooks,
} from '@/lib/integration-api';
import { IntegrationClient } from '@/components/integration/IntegrationClient';
import { getSessionUser } from '@/lib/auth';
import { sectionStateOf } from '@/lib/section-state';
import { DELIVERY_STATUSES } from '@/lib/integration-shared';

type Search = { deliveryStatus?: string; deliveryPage?: string };

export default function Page({ searchParams }: { searchParams: Promise<Search> }) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading…</p>}>
      <Content searchParams={searchParams} />
    </Suspense>
  );
}

async function Content({ searchParams }: { searchParams: Promise<Search> }) {
  await io();
  const sp = await searchParams;
  const status = (DELIVERY_STATUSES as readonly string[]).includes(sp.deliveryStatus ?? '')
    ? sp.deliveryStatus! : '';
  const page = Math.max(1, Number(sp.deliveryPage) || 1);
  const pageSize = 20;
  const session = await getSessionUser();
  const [catalog, systems, webhooks, deliveries, health] = await Promise.all([
    adapterCatalog(), listSystems(), listWebhooks(),
    listDeliveriesPaged(status, page, pageSize), healthSummary(),
  ]);
  return (
    <div>
      <PageHeader
        title="Integration — dispatcher, adapters & import/export"
        subtitle="Signed webhooks with retry/DLQ/receipts, 7 typed adapter placeholders (no vendor frozen), import/export pipeline."
      />
      <IntegrationClient data={{
        points: catalog.data?.points ?? [],
        systems: systems.data?.items ?? [],
        webhooks: webhooks.data?.items ?? [],
        deliveries: deliveries.data?.items ?? [],
        deliveriesTotal: deliveries.data?.total ?? 0,
        deliveriesPage: page,
        deliveriesPageSize: pageSize,
        deliveryStatus: status,
        deliveriesNote: deliveries.data?.note ?? null,
        health: health.data,
        permissions: session?.permissions ?? [],
        errors: {
          catalog: sectionStateOf(catalog),
          systems: sectionStateOf(systems),
          webhooks: sectionStateOf(webhooks),
          deliveries: sectionStateOf(deliveries),
          health: sectionStateOf(health),
        },
      }} />
    </div>
  );
}
