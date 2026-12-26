// Slice 14 integration admin (S-E11.19 / SCR-163…174 consolidated):
// dashboard + health, 7 adapter points (NOT_CONFIGURED placeholders),
// external systems, webhook subscriptions, failure queue with replay,
// import/export centre. Permission-gated actions; responsive web UI.
'use client';
import { useState, useTransition, type ReactNode } from 'react';
import { useRouter } from 'next/navigation';
import {
  DELIVERY_STATUSES, IMPORT_ENTITY_TYPES, SYSTEM_TYPES, deliveryTone, isReplayable,
  parseMapping, type AdapterPoint, type ExternalSystem,
  type HealthSummary, type Webhook, type WebhookDelivery,
} from '@/lib/integration-shared';
import {
  createSystemAction, createWebhookAction, deleteSystemAction,
  deleteWebhookAction, dispatchRunAction, exportAction, importAction,
  replayAction, systemVerbAction, updateSystemAction, updateWebhookAction,
  webhookVerbAction, type IntegrationActionResult,
} from './actions';
import type { SectionState } from '@/lib/section-state';
import SectionError from '@/components/ui/SectionError';

const input = 'min-h-[44px] rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none focus-visible:ring-2 focus-visible:ring-teal-400';
const btn = 'min-h-[44px] rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40 focus-visible:ring-2 focus-visible:ring-teal-400';
const section = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const heading = 'mb-3 text-base font-semibold text-ink-strong';

export type IntegrationData = {
  points: AdapterPoint[];
  systems: ExternalSystem[];
  webhooks: Webhook[];
  deliveries: WebhookDelivery[];
  deliveriesTotal: number;
  deliveriesPage: number;
  deliveriesPageSize: number;
  deliveryStatus: string;
  deliveriesNote: string | null;
  health: HealthSummary | null;
  permissions: string[];
  errors: Record<string, SectionState>;
};

export function IntegrationClient({ data }: { data: IntegrationData }) {
  const router = useRouter();
  const [, start] = useTransition();
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const run = (p: Promise<IntegrationActionResult>) => start(async () => {
    const r = await p;
    setErr(r.ok ? null : r.error ?? 'Failed');
    setMsg(r.ok ? r.note ?? 'Done' : null);
    if (r.ok) router.refresh();
  });
  const banner: ReactNode = (
    <>
      {err && <div role="alert" className="mb-4 rounded-lg border border-red-500 bg-red-500/10 px-4 py-2 text-sm text-red-300">{err}</div>}
      {msg && <div role="status" className="mb-4 break-all rounded-lg border border-teal-500 bg-teal-500/10 px-4 py-2 text-sm text-teal-200">{msg}</div>}
    </>
  );

  const canWrite = data.permissions.includes('integration.write');
  const canDispatch = data.permissions.includes('integration.dispatch');
  const canImportExport = data.permissions.includes('integration.importexport');

  const [code, setCode] = useState(''); const [name, setName] = useState('');
  const [systemType, setSystemType] = useState<string>('PAYMENT');
  const [baseUrl, setBaseUrl] = useState('');
  const [hookSystem, setHookSystem] = useState('');
  const [eventType, setEventType] = useState('');
  const [targetUrl, setTargetUrl] = useState('');
  const [entityType, setEntityType] = useState<string>('SKU');
  const [importContent, setImportContent] = useState('');
  const [mappingText, setMappingText] = useState('');
  const [commitPolicy, setCommitPolicy] = useState('COMMIT_VALID');
  const [exportRows, setExportRows] = useState('');
  const [schedule, setSchedule] = useState('');

  const failures = data.deliveries.filter((d) => isReplayable(d.status));
  const [editSystem, setEditSystem] = useState<ExternalSystem | null>(null);
  const [editHook, setEditHook] = useState<Webhook | null>(null);
  const totalPages = Math.max(1, Math.ceil(data.deliveriesTotal / data.deliveriesPageSize));
  const pageHref = (pg: number) =>
    `/app/integration?deliveryStatus=${encodeURIComponent(data.deliveryStatus)}&deliveryPage=${pg}`;

  return <div>{banner}
    <section className={section} aria-label="Integration health">
      <h2 className={heading}>Health</h2>
      <SectionError state={data.errors.health} what="Integration health" />
      {data.health ? (
        <p className="text-sm text-slate-300">
          {data.health.externalSystems} external systems ·{' '}
          {data.health.activeWebhooks} active webhooks ·{' '}
          {data.health.pending} pending · {data.health.retrying} retrying ·{' '}
          <strong>{data.health.deadLetter} dead-letter (DLQ)</strong> ·{' '}
          {data.health.delivered} delivered · {data.health.importJobs} imports ·{' '}
          {data.health.exportJobs} exports.
          <span className="mt-1 block text-slate-400">{data.health.dispatcherNote}</span>
        </p>
      ) : <p className="text-sm text-slate-400">Health not loaded — see the error above.</p>}
      <button className={`${btn} mt-3`} disabled={!canDispatch}
        onClick={() => run(dispatchRunAction())}>
        Run dispatcher now
      </button>
      {!canDispatch && <span className="ml-2 text-xs text-slate-400">Needs integration.dispatch</span>}
    </section>

    <section className={section} aria-label="Adapter points">
      <h2 className={heading}>7 external integration points — placeholders</h2>
      <SectionError state={data.errors.catalog} what="Adapter catalog" />
      <p className="mb-3 text-sm text-slate-400">
        Interface + config only. No vendor is named or frozen; every adapter
        call answers NOT_CONFIGURED until Babi freezes a vendor.
        E-commerce/marketplace is a channel adapter (reversible default,
        build-vs-buy not frozen) — no storefront is built.
      </p>
      <ul className="grid gap-2 sm:grid-cols-2">
        {data.points.map((p) => (
          <li key={p.point} className="rounded-lg border border-panel-border p-3 text-sm">
            <strong>{p.point}</strong>{' '}
            <span className="rounded bg-amber-500/20 px-1.5 py-0.5 text-xs text-amber-300">NOT_CONFIGURED</span>
            <span className="mt-1 block text-slate-400">
              {p.operations.join(' · ')}<br />
              Config: {p.requiredConfigKeys.join(', ')}
            </span>
          </li>
        ))}
      </ul>
    </section>

    <section className={section} aria-label="External systems">
      <h2 className={heading}>External systems</h2>
      <SectionError state={data.errors.systems} what="External systems" />
      {data.systems.length === 0
        ? <p className="text-sm text-slate-400">None registered yet.</p>
        : <ul className="text-sm">{data.systems.map((s) => (
            <li key={s.id} className="border-t border-panel-border py-2">
              {s.code} · {s.name} · {s.systemType} · <strong>{s.status}</strong>
              {s.baseUrl ? ` · ${s.baseUrl}` : ''}
              <span className="mt-1 flex flex-wrap gap-2">
                <button className={btn} disabled={!canWrite} onClick={() => setEditSystem({ ...s })}>Edit</button>
                {s.status !== 'ACTIVE'
                  ? <button className={btn} disabled={!canWrite} onClick={() => run(systemVerbAction(s.id, 'activate'))}>Activate</button>
                  : <button className={btn} disabled={!canWrite} onClick={() => run(systemVerbAction(s.id, 'deactivate'))}>Deactivate</button>}
                <button className={btn} disabled={!canWrite}
                  onClick={() => { if (window.confirm(`Delete external system ${s.code}?`)) run(deleteSystemAction(s.id)); }}>
                  Delete</button>
              </span>
            </li>))}</ul>}
      {editSystem && (
        <div className="mt-3 flex flex-wrap items-end gap-2 rounded-lg border border-panel-border p-3">
          <span className="text-sm">Edit {editSystem.code} ({editSystem.systemType} — code/type fixed)</span>
          <input className={input} aria-label="Edit system name" value={editSystem.name}
            onChange={(e) => setEditSystem({ ...editSystem, name: e.target.value })} />
          <input className={input} aria-label="Edit system base URL" placeholder="Base URL (optional)"
            value={editSystem.baseUrl ?? ''}
            onChange={(e) => setEditSystem({ ...editSystem, baseUrl: e.target.value })} />
          <button className={btn} disabled={!canWrite}
            onClick={() => run(updateSystemAction(editSystem.id, editSystem.name, editSystem.baseUrl ?? ''),
              )}>Save</button>
          <button className={btn} onClick={() => setEditSystem(null)}>Cancel</button>
        </div>)}
      <div className="mt-3 flex flex-wrap gap-2">
        <input className={input} placeholder="Code" value={code} onChange={(e) => setCode(e.target.value)} aria-label="System code" />
        <input className={input} placeholder="Name" value={name} onChange={(e) => setName(e.target.value)} aria-label="System name" />
        <select className={input} value={systemType} onChange={(e) => setSystemType(e.target.value)} aria-label="System type">
          {SYSTEM_TYPES.map((t) => <option key={t}>{t}</option>)}
        </select>
        <input className={input} placeholder="Base URL (optional)" value={baseUrl} onChange={(e) => setBaseUrl(e.target.value)} aria-label="Base URL" />
        <button className={btn} disabled={!canWrite}
          onClick={() => run(createSystemAction(code, name, systemType, baseUrl))}>
          Register system
        </button>
      </div>
    </section>

    <section className={section} aria-label="Webhooks">
      <h2 className={heading}>Webhook subscriptions (signed dispatch)</h2>
      <SectionError state={data.errors.webhooks} what="Webhooks" />
      <p className="mb-2 text-sm text-slate-400">
        Event pattern: exact, <code>Order.*</code> family, or <code>*</code>.
        Payloads are versioned envelopes, HMAC-SHA256 signed
        (<code>X-Anaya-Signature</code>), retried with backoff, then
        dead-lettered with receipts.
      </p>
      {data.webhooks.length === 0
        ? <p className="text-sm text-slate-400">No subscriptions yet.</p>
        : <ul className="text-sm">{data.webhooks.map((w) => (
            <li key={w.id} className="border-t border-panel-border py-2">
              {w.eventType} → {w.targetUrl} · <strong>{w.status}</strong>
              <span className="text-xs text-slate-400"> · system {w.externalSystemId.slice(0, 8)}…</span>
              <span className="mt-1 flex flex-wrap gap-2">
                <button className={btn} disabled={!canWrite} onClick={() => setEditHook({ ...w })}>Edit</button>
                {w.status !== 'ACTIVE'
                  ? <button className={btn} disabled={!canWrite} onClick={() => run(webhookVerbAction(w.id, 'activate'))}>Activate</button>
                  : <button className={btn} disabled={!canWrite} onClick={() => run(webhookVerbAction(w.id, 'deactivate'))}>Deactivate</button>}
                <button className={btn} disabled={!canWrite}
                  onClick={() => { if (window.confirm(`Delete webhook ${w.eventType}?`)) run(deleteWebhookAction(w.id)); }}>
                  Delete</button>
              </span>
            </li>))}</ul>}
      {editHook && (
        <div className="mt-3 flex flex-wrap items-end gap-2 rounded-lg border border-panel-border p-3">
          <span className="text-sm">Edit webhook</span>
          <input className={input} aria-label="Edit event type" value={editHook.eventType}
            onChange={(e) => setEditHook({ ...editHook, eventType: e.target.value })} />
          <input className={input} aria-label="Edit target URL" value={editHook.targetUrl}
            onChange={(e) => setEditHook({ ...editHook, targetUrl: e.target.value })} />
          <button className={btn} disabled={!canWrite}
            onClick={() => run(updateWebhookAction(editHook.id, editHook.eventType, editHook.targetUrl))}>Save</button>
          <button className={btn} onClick={() => setEditHook(null)}>Cancel</button>
        </div>)}
      <div className="mt-3 flex flex-wrap gap-2">
        <select className={input} value={hookSystem} onChange={(e) => setHookSystem(e.target.value)} aria-label="External system">
          <option value="">Choose system…</option>
          {data.systems.map((s) => <option key={s.id} value={s.id}>{s.code}</option>)}
        </select>
        <input className={input} value={eventType} onChange={(e) => setEventType(e.target.value)} aria-label="Event type pattern" />
        <input className={input} placeholder="https://…/hook" value={targetUrl} onChange={(e) => setTargetUrl(e.target.value)} aria-label="Target URL" />
        <button className={btn} disabled={!canWrite || !hookSystem}
          onClick={() => run(createWebhookAction(hookSystem, eventType, targetUrl))}>
          Subscribe
        </button>
      </div>
    </section>

    <section className={section} aria-label="Failure queue">
      <h2 className={heading}>Deliveries / failure queue / DLQ ({data.deliveriesTotal})</h2>
      <SectionError state={data.errors.deliveries} what="Webhook deliveries" />
      <form method="get" className="mb-3 flex flex-wrap items-end gap-2">
        <label className="flex flex-col gap-1 text-xs text-slate-400">Status filter
          <select name="deliveryStatus" className={input} defaultValue={data.deliveryStatus}>
            <option value="">All statuses</option>
            {DELIVERY_STATUSES.map((st) => <option key={st} value={st}>{st}</option>)}
          </select></label>
        <input type="hidden" name="deliveryPage" value="1" />
        <button className={btn} type="submit">Filter</button>
        <span className="text-xs text-slate-400">
          {failures.length} replayable on this page · page {data.deliveriesPage} of {totalPages}</span>
      </form>
      {data.deliveriesNote && (
        <p role="status" className="mb-3 rounded-lg border border-amber-500 bg-amber-500/10 px-3 py-2 text-sm text-amber-300">
          {data.deliveriesNote}</p>)}
      {data.deliveries.length === 0
        ? <p className="text-sm text-slate-400">No deliveries match this filter.</p>
        : <ul className="text-sm">{data.deliveries.map((d) => (
            <li key={d.id} className="flex flex-wrap items-center gap-2 border-t border-panel-border py-1">
              <span className={deliveryTone(d.status) === 'red' ? 'text-red-300'
                : deliveryTone(d.status) === 'green' ? 'text-green-300' : 'text-amber-300'}>
                {d.status}
              </span>
              <span>attempts {d.attempts}</span>
              {d.lastError && <span className="text-slate-400">{d.lastError}</span>}
              {isReplayable(d.status) && (
                <button className={btn} disabled={!canDispatch}
                  onClick={() => run(replayAction(d.id))}>
                  Replay
                </button>
              )}
              {!canDispatch && isReplayable(d.status) &&
                <span className="text-xs text-slate-400">Needs integration.dispatch</span>}
            </li>))}</ul>}
      <nav className="mt-3 flex flex-wrap gap-2" aria-label="Deliveries pagination">
        {data.deliveriesPage > 1 &&
          <a className={btn} href={pageHref(data.deliveriesPage - 1)}>← Previous</a>}
        {data.deliveriesPage < totalPages &&
          <a className={btn} href={pageHref(data.deliveriesPage + 1)}>Next →</a>}
      </nav>
    </section>

    <section className={section} aria-label="Import export centre">
      <h2 className={heading}>Import / export centre</h2>
      <p className="mb-3 text-sm text-slate-400">
        Import validates every row (mapping template, duplicate keys,
        phone-first customers), reports errors per row, and commits valid
        rows to staging for the owning service — dry-run first.
      </p>
      <div className="flex flex-wrap gap-2">
        <select className={input} value={entityType} onChange={(e) => setEntityType(e.target.value)} aria-label="Import entity type">
          {IMPORT_ENTITY_TYPES.map((t) => <option key={t}>{t}</option>)}
        </select>
        <select className={input} value={commitPolicy} onChange={(e) => setCommitPolicy(e.target.value)} aria-label="Commit policy">
          <option>COMMIT_VALID</option><option>ALL_OR_NOTHING</option>
        </select>
      </div>
      <label className="mt-3 block text-sm text-slate-300">
        CSV content
        <textarea className={`${input} mt-1 w-full`} rows={5} value={importContent}
          placeholder="Paste CSV with a header row — dry-run first" 
          onChange={(e) => setImportContent(e.target.value)} />
      </label>
      <label className="mt-2 block text-sm text-slate-300">
        Mapping (one source=target per line, optional)
        <textarea className={`${input} mt-1 w-full`} rows={2} value={mappingText}
          onChange={(e) => setMappingText(e.target.value)}
          placeholder={'Item Code=code'} />
      </label>
      <div className="mt-3 flex flex-wrap gap-2">
        <button className={btn} disabled={!canImportExport}
          onClick={() => run(importAction(entityType, 'CSV', importContent,
            parseMapping(mappingText), commitPolicy, true))}>
          Dry-run import
        </button>
        <button className={btn} disabled={!canImportExport}
          onClick={() => run(importAction(entityType, 'CSV', importContent,
            parseMapping(mappingText), commitPolicy, false))}>
          Commit import
        </button>
      </div>
      <label className="mt-4 block text-sm text-slate-300">
        Export rows (JSON array)
        <textarea className={`${input} mt-1 w-full`} rows={3} value={exportRows}
          placeholder='JSON array of row objects, e.g. [{"code":"…"}]' 
          onChange={(e) => setExportRows(e.target.value)} />
      </label>
      <div className="mt-3 flex flex-wrap gap-2">
        <select className={input} value={schedule} onChange={(e) => setSchedule(e.target.value)} aria-label="Export schedule">
          <option value="">No schedule</option>
          <option>HOURLY</option><option>DAILY</option><option>WEEKLY</option>
        </select>
        <button className={btn} disabled={!canImportExport}
          onClick={() => run(exportAction(entityType, 'CSV', exportRows, schedule))}>
          Generate export
        </button>
        {!canImportExport && <span className="text-xs text-slate-400">Needs integration.importexport</span>}
      </div>
    </section>
  </div>;
}
