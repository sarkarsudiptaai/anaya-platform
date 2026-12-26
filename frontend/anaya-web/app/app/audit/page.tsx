// Slice B audit: event list/search (Exceptions audit-events), platform
// config audit (Identity), POS audit log, hash-chain verify, webhook
// delivery trail with replay where the backend supports it (integration
// deliveries only — audit rows are append-only, never replayed).
// Each section reports its own permission/unreachable state.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import ListPager from '@/components/ui/ListPager';
import SectionError from '@/components/ui/SectionError';
import { ReplayButton } from '@/components/audit/AuditClient';
import { listAuditEvents, listPosAuditLog } from '@/lib/audit-api';
import { getSessionUser } from '@/lib/auth';
import { verifyAudit } from '@/lib/engines-api';
import { healthSummary, listDeliveriesPaged } from '@/lib/integration-api';
import { parsePage } from '@/lib/list-utils';
import { listPlatformAudit } from '@/lib/platform-api';
import { sectionStateOf } from '@/lib/section-state';

type SP = {
  q?: string; action?: string; entityType?: string;
  page?: string; platformPage?: string; posPage?: string; deliveryPage?: string;
  deliveryStatus?: string;
};

export default function Page({ searchParams }: { searchParams: Promise<SP> }) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading audit…</p>}>
      <Content searchParams={searchParams} />
    </Suspense>
  );
}

const input = 'min-h-[44px] rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500';
const sec = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const head = 'mb-2 text-base font-semibold text-ink-strong';

async function Content({ searchParams }: { searchParams: Promise<SP> }) {
  await io();
  const sp = await searchParams;
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  const page = parsePage(sp.page);
  const platformPage = parsePage(sp.platformPage);
  const posPage = parsePage(sp.posPage);
  const deliveryPage = parsePage(sp.deliveryPage);
  const action = sp.action?.trim() || undefined;
  const entityType = sp.entityType?.trim() || undefined;
  const q = sp.q?.trim() ?? '';

  const [audit, health, deliveries, events, platform, pos] = await Promise.all([
    verifyAudit(), healthSummary(),
    listDeliveriesPaged(sp.deliveryStatus ?? '', deliveryPage, 20),
    listAuditEvents({ page, pageSize: 20, action, entityType }),
    listPlatformAudit(platformPage, 20, entityType),
    listPosAuditLog({ page: posPage, pageSize: 20, action }),
  ]);
  // Free-text q filters the loaded page honestly (backend filters are
  // action/entityType; there is no full-text audit search endpoint).
  const match = (text: string) => !q || text.toLowerCase().includes(q.toLowerCase());
  const eventRows = (events.data?.items ?? []).filter((e) =>
    match(`${e.action} ${e.entityType} ${e.entityId} ${e.actorId}`));
  const platformRows = (platform.data?.items ?? []).filter((a) =>
    match(`${a.action} ${a.entityType} ${a.entityKey}`));
  const posRows = (pos.data?.items ?? []).filter((a) =>
    match(`${a.action} ${a.entityType} ${a.entityId} ${a.reason ?? ''}`));
  const baseParams = {
    q: q || undefined, action, entityType,
    deliveryStatus: sp.deliveryStatus || undefined,
  };

  return (
    <div>
      <PageHeader title="Audit & history"
        subtitle="Who did what, when — audit events, platform config changes, POS sensitive actions, delivery receipts. Audit rows are append-only." />

      <form method="get" className="mb-6 flex flex-wrap items-end gap-2" aria-label="Audit search">
        <label className="text-sm text-slate-400">Search loaded page
          <input name="q" type="search" defaultValue={q} className={`${input} block`} placeholder="text…" /></label>
        <label className="text-sm text-slate-400">Action (server filter)
          <input name="action" defaultValue={action ?? ''} className={`${input} block`} placeholder="e.g. VOID" /></label>
        <label className="text-sm text-slate-400">Entity type (server filter)
          <input name="entityType" defaultValue={entityType ?? ''} className={`${input} block`} placeholder="e.g. Sale" /></label>
        <button type="submit" className="min-h-[44px] rounded-lg border border-teal-500/60 px-4 py-2 text-sm font-medium text-teal-300">Search</button>
        {(q || action || entityType) ? (
          <a href="/app/audit" className="min-h-[44px] rounded-lg border border-panel-border px-4 py-2 text-sm text-ink-strong no-underline">Clear</a>
        ) : null}
      </form>

      <section className={sec}>
        <h2 className={head}>Audit chain</h2>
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
      </section>

      <section className={sec} aria-label="Audit events">
        <h2 className={head}>Audit events (exceptions.read)</h2>
        <SectionError state={sectionStateOf(events)} what="Audit events" />
        {events.live && eventRows.length === 0 ? (
          <p className="text-sm text-slate-400">No audit events match on this page.</p>) : null}
        <ul className="divide-y divide-slate-800 text-sm">
          {eventRows.map((e) => (
            <li key={e.id} className="py-2">
              <strong className="text-white">{e.action}</strong>
              <span className="ml-2 text-slate-400">
                {e.entityType} · {e.entityId} · actor {e.actorId} ·{' '}
                {new Date(e.createdAt).toLocaleString('en-IN')}
              </span>
              {e.beforePayload || e.afterPayload ? (
                <details className="mt-1 text-xs text-slate-500">
                  <summary>Before / after</summary>
                  <pre className="overflow-x-auto whitespace-pre-wrap">{e.beforePayload ?? '—'} → {e.afterPayload ?? '—'}</pre>
                </details>
              ) : null}
            </li>))}
        </ul>
        <ListPager base="/app/audit" params={baseParams} page={page}
          total={events.data?.total ?? 0} pageSize={20} label="Audit events" />
      </section>

      <section className={sec} aria-label="Platform audit">
        <h2 className={head}>Platform config audit (platform.config.read)</h2>
        <SectionError state={sectionStateOf(platform)} what="Platform audit" />
        {platform.live && platformRows.length === 0 ? (
          <p className="text-sm text-slate-400">No platform config changes match on this page.</p>) : null}
        <ul className="divide-y divide-slate-800 text-sm">
          {platformRows.map((a) => (
            <li key={a.id} className="py-2">
              <strong className="text-white">{a.action}</strong>
              <span className="ml-2 text-slate-400">
                {a.entityType} · {a.entityKey} · {new Date(a.createdAt).toLocaleString('en-IN')}
                {a.beforeValue || a.afterValue ? ` · ${a.beforeValue ?? '—'} → ${a.afterValue ?? '—'}` : ''}
              </span>
            </li>))}
        </ul>
        <ListPager base="/app/audit" params={baseParams} page={platformPage}
          total={platform.data?.total ?? 0} pageSize={20} pageParam="platformPage" label="Platform audit" />
      </section>

      <section className={sec} aria-label="POS audit log">
        <h2 className={head}>POS audit log (pos.audit.read)</h2>
        <SectionError state={sectionStateOf(pos)} what="POS audit log" />
        {pos.live && posRows.length === 0 ? (
          <p className="text-sm text-slate-400">No POS audit entries match on this page.</p>) : null}
        <ul className="divide-y divide-slate-800 text-sm">
          {posRows.map((a) => (
            <li key={a.id} className="py-2">
              <strong className="text-white">{a.action}</strong>
              <span className="ml-2 text-slate-400">
                {a.entityType} · {a.entityId} · actor {a.actorId}
                {a.approverId ? ` · approver ${a.approverId}` : ''}
                {a.reason ? ` · ${a.reason}` : ''} · {new Date(a.createdAt).toLocaleString('en-IN')}
              </span>
            </li>))}
        </ul>
        <ListPager base="/app/audit" params={baseParams} page={posPage}
          total={pos.data?.total ?? 0} pageSize={20} pageParam="posPage" label="POS audit" />
      </section>

      <section className={sec} aria-label="Webhook delivery trail">
        <h2 className={head}>Webhook delivery trail</h2>
        <SectionError state={sectionStateOf(deliveries)} what="Webhook deliveries" />
        {health.data && (
          <p className="mb-2 text-sm text-slate-300">
            {health.data.delivered} delivered · {health.data.retrying} retrying ·{' '}
            {health.data.deadLetter} dead-letter.
          </p>
        )}
        {deliveries.data?.note ? (
          <p className="mb-2 text-xs text-amber-300">{deliveries.data.note}</p>) : null}
        <form method="get" className="mb-3 flex flex-wrap items-end gap-2">
          {q ? <input type="hidden" name="q" value={q} /> : null}
          <label className="text-sm text-slate-400">Delivery status
            <select name="deliveryStatus" defaultValue={sp.deliveryStatus ?? ''} className={`${input} block`}>
              <option value="">All</option><option value="PENDING">PENDING</option>
              <option value="DELIVERED">DELIVERED</option><option value="FAILED">FAILED</option>
              <option value="RETRYING">RETRYING</option><option value="DEAD_LETTER">DEAD_LETTER</option>
            </select></label>
          <button type="submit" className="min-h-[44px] rounded-lg border border-teal-500/60 px-4 py-2 text-sm font-medium text-teal-300">Filter</button>
        </form>
        <ul className="divide-y divide-slate-800 text-sm">
          {(deliveries.data?.items ?? []).map((d) => (
            <li key={d.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
              <span>
                <strong className="text-white">{d.status}</strong>
                <span className="ml-2 text-slate-400">
                  attempts {d.attempts}
                  {d.lastError ? ` · ${d.lastError}` : ''}
                  {d.deliveredAt ? ` · ${d.deliveredAt}` : ''}
                </span>
              </span>
              <ReplayButton deliveryId={d.id} status={d.status}
                canReplay={permissions.includes('integration.dispatch')} />
            </li>))}
        </ul>
        <ListPager base="/app/audit" params={baseParams} page={deliveryPage}
          total={deliveries.data?.total ?? 0} pageSize={20} pageParam="deliveryPage" label="Deliveries" />
        <p className="mt-2 text-xs text-muted">
          Replay re-queues a failed/dead-letter webhook delivery. Audit
          events themselves have no replay — they are the record, not work.
        </p>
      </section>
    </div>
  );
}
