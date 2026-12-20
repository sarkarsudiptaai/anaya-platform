// Slice 14 integration admin (S-E11.19, SCR-163…174 consolidated):
// live through the Gateway; honest unreachable/forbidden state, no demo.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import {
  adapterCatalog, healthSummary, listDeliveries, listSystems, listWebhooks,
} from '@/lib/integration-api';
import { IntegrationClient } from '@/components/integration/IntegrationClient';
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
  const [catalog, systems, webhooks, deliveries, health] = await Promise.all([
    adapterCatalog(), listSystems(), listWebhooks(), listDeliveries(),
    healthSummary(),
  ]);
  const live = catalog.live || systems.live;
  return (
    <div>
      <PageHeader
        title="Integration — dispatcher, adapters & import/export"
        subtitle="Signed webhooks with retry/DLQ/receipts, 7 typed adapter placeholders (no vendor frozen), import/export pipeline."
      />
      {!live && (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          Backend unreachable or permission missing — no figures shown rather than demo values.
        </div>
      )}
      <IntegrationClient data={{
        points: catalog.data?.points ?? [],
        systems: systems.data?.items ?? [],
        webhooks: webhooks.data?.items ?? [],
        deliveries: deliveries.data?.items ?? [],
        health: health.data,
        permissions: session?.permissions ?? [],
      }} />
    </div>
  );
}
