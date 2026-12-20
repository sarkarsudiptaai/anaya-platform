// Slice 14 audit/history (S-E11.29): hash-chained audit verification +
// integration delivery trail. Who/when/what timelines per document live
// on their owning screens; this is the integrity + export surface.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import { verifyAudit } from '@/lib/engines-api';
import { healthSummary, listDeliveries } from '@/lib/integration-api';

export default function Page() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading…</p>}>
      <Content />
    </Suspense>
  );
}

async function Content() {
  await io();
  const [audit, health, deliveries] = await Promise.all([
    verifyAudit(), healthSummary(), listDeliveries(),
  ]);
  return (
    <div>
      <PageHeader title="Audit & history"
        subtitle="Tamper-evident audit chain, delivery receipts, change history." />
      <section className="mb-6 rounded-xl border border-panel-border bg-panel p-4">
        <h2 className="mb-2 text-base font-semibold text-ink-strong">Audit chain</h2>
        {audit.live && audit.data ? (
          <p className="text-sm text-slate-300" role="status">
            {audit.data.entries} entries · chain{' '}
            {audit.data.intact ? 'INTACT' : `BROKEN at index ${audit.data.firstBrokenIndex}`}
          </p>
        ) : (
          <p className="text-sm text-amber-300">
            Audit service unreachable or permission missing — no verdict shown.
          </p>
        )}
        <p className="mt-2 text-sm text-muted">
          Price/stock/bill/approval timelines answer who/when/old/new on
          their owning screens (catalog, stock depth, POS audit,
          exceptions approvals inbox).
        </p>
      </section>
      <section className="rounded-xl border border-panel-border bg-panel p-4">
        <h2 className="mb-2 text-base font-semibold text-ink-strong">
          Webhook delivery trail
        </h2>
        {health.data && (
          <p className="text-sm text-slate-300">
            {health.data.delivered} delivered · {health.data.retrying} retrying ·{' '}
            {health.data.deadLetter} dead-letter. Every attempt keeps a
            signed receipt (status, error, signature, time).
          </p>
        )}
        <ul className="mt-2 text-sm">
          {(deliveries.data?.items ?? []).slice(0, 20).map((d) => (
            <li key={d.id} className="border-t border-panel-border py-1">
              {d.status} · attempts {d.attempts}
              {d.lastError ? ` · ${d.lastError}` : ''}
              {d.deliveredAt ? ` · ${d.deliveredAt}` : ''}
            </li>
          ))}
        </ul>
      </section>
    </div>
  );
}
