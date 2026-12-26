// Slice B Admin masters: organisation, regions, stores, registers,
// approval limits, data scopes, platform audit, numbering gaps and
// approval delegate/cancel. Live-first, per-section errors, draft-
// persisted forms, permission-gated writes (server re-checks).
'use client';
import { useState, type ReactNode } from 'react';
import { useRouter } from 'next/navigation';
import SectionError from '@/components/ui/SectionError';
import type { SectionState } from '@/lib/section-state';
import type {
  ApprovalLimit, Organisation, Region, Register, Store,
} from '@/lib/identity-api';
import type {
  ApprovalRequest, DataScope, NumberingGap, PlatformAudit,
} from '@/lib/platform-shared';
import { useFormDraft } from '@/lib/draft';
import { filterBySearch } from '@/lib/list-utils';
import {
  cancelApprovalAction, delegateApprovalAction, grantScopeAction,
  revokeScopeAction, saveApprovalLimitAction, saveOrganisationAction,
  saveRegionAction, saveRegisterAction, saveStoreAction, type MastersResult,
} from './masters-actions';

const input = 'min-h-[44px] w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn = 'min-h-[44px] rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';
const sec = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const head = 'mb-3 text-base font-semibold text-ink-strong';
function F({ label, children }: { label: string; children: ReactNode }) {
  return <label className="flex flex-col gap-1 text-xs text-slate-400">{label}{children}</label>;
}
function Rows({ children }: { children: ReactNode }) {
  return <ul className="mb-3 divide-y divide-slate-800 text-sm">{children}</ul>;
}
function Row({ children }: { children: ReactNode }) {
  return <li className="flex flex-wrap items-center justify-between gap-2 py-2">{children}</li>;
}

export type MastersData = {
  organisations: Organisation[]; regions: Region[]; stores: Store[];
  registers: Register[]; approvalLimits: ApprovalLimit[];
  dataScopes: DataScope[]; platformAudit: PlatformAudit[];
  numberingGaps: NumberingGap[]; requests: ApprovalRequest[];
  users: { id: string; label: string }[]; roles: { id: string; label: string }[];
  permissions: string[]; errors: Record<string, SectionState>;
};

export default function MastersClient({ data }: { data: MastersData }) {
  const router = useRouter();
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [query, setQuery] = useState('');
  const canStores = data.permissions.includes('identity.stores.manage');
  const canOrg = data.permissions.includes('identity.tenants.manage');
  const canLimits = data.permissions.includes('identity.approval-limits.manage');
  const canPlatform = data.permissions.includes('platform.config.manage');
  const canApprove = data.permissions.includes('platform.approval.act');

  const [org, setOrg, clearOrg, orgDraft] = useFormDraft('admin-organisation',
    { id: '', legalName: '', gstin: '', pan: '' });
  const [region, setRegion, clearRegion] = useFormDraft('admin-region',
    { id: '', organisationId: '', code: '', name: '' });
  const [store, setStore, clearStore] = useFormDraft('admin-store',
    { id: '', regionId: '', code: '', name: '', storeType: 'RETAIL' });
  const [register, setRegister, clearRegister] = useFormDraft('admin-register',
    { id: '', storeId: '', code: '', name: '', openingCash: '0' });
  const [limit, setLimit, clearLimit] = useFormDraft('admin-approval-limit',
    { id: '', roleId: '', documentType: '', maxAmount: '', requiresChecker: true });
  const [scope, setScope, clearScope] = useFormDraft('admin-data-scope',
    { userId: '', scopeType: 'STORE', scopeId: '' });
  const [delegateTo, setDelegateTo] = useState<Record<string, string>>({});

  async function run(work: () => Promise<MastersResult>, clear?: () => void) {
    setBusy(true); setError(null); setNote(null);
    try {
      const r = await work();
      if (!r.ok) setError(r.error ?? 'That did not go through.');
      else { setNote(r.note ?? 'Saved.'); clear?.(); router.refresh(); }
    } catch { setError('Could not reach the Anaya services.'); }
    finally { setBusy(false); }
  }
  const orgName = (id: string) => data.organisations.find((o) => o.id === id)?.legalName ?? id;
  const regionName = (id: string | null) => id ? (data.regions.find((r) => r.id === id)?.name ?? id) : '—';
  const storeName = (id: string) => data.stores.find((s) => s.id === id)?.name ?? id;
  const roleName = (id: string) => data.roles.find((r) => r.id === id)?.label ?? id;
  const userName = (id: string) => data.users.find((u) => u.id === id)?.label ?? id;
  const stores = filterBySearch(data.stores, query, (s) => [s.code, s.name, s.storeType, s.status]);
  const registers = filterBySearch(data.registers, query, (r) => [r.code, r.name, storeName(r.storeId)]);

  return (
    <div>
      <h2 className="mb-2 text-xl font-semibold text-ink-strong">Shop structure &amp; access scope</h2>
      <p className="mb-4 text-sm text-muted">
        Organisation → regions → stores → registers, who may approve how much,
        and which data each person may see. Forms keep a device-local draft
        across refresh; saved values come back from the server.
        {orgDraft ? ' A draft was restored.' : ''}
      </p>
      {error ? <p role="alert" className="mb-3 rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">{error}</p> : null}
      {note ? <p role="status" className="mb-3 rounded-lg border border-emerald-900 bg-emerald-950/60 px-4 py-3 text-sm text-emerald-200">{note}</p> : null}
      <label className="mb-4 block max-w-md text-sm">
        <span className="sr-only">Search stores and registers</span>
        <input type="search" value={query} onChange={(e) => setQuery(e.target.value)}
          placeholder="Search stores / registers…" className={input} />
      </label>

      <section className={sec} aria-label="Organisation">
        <h3 className={head}>Organisation</h3>
        <SectionError state={data.errors.organisations} what="Organisations" />
        <Rows>{data.organisations.map((o) => (
          <Row key={o.id}>
            <span><strong className="text-white">{o.legalName ?? '(unnamed)'}</strong>
              <span className="ml-2 text-slate-400">GSTIN {o.gstin ?? '—'} · PAN {o.pan ?? '—'} · {o.status}</span></span>
            {canOrg ? <button type="button" className={btn} onClick={() =>
              setOrg({ id: o.id, legalName: o.legalName ?? '', gstin: o.gstin ?? '', pan: o.pan ?? '' })}>Edit</button> : null}
          </Row>))}</Rows>
        {canOrg ? (
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-3">
            <F label="Legal name"><input className={input} value={org.legalName} onChange={(e) => setOrg({ ...org, legalName: e.target.value })} /></F>
            <F label="GSTIN"><input className={input} value={org.gstin} onChange={(e) => setOrg({ ...org, gstin: e.target.value })} /></F>
            <F label="PAN"><input className={input} value={org.pan} onChange={(e) => setOrg({ ...org, pan: e.target.value })} /></F>
            <button type="button" className={btn} disabled={busy}
              onClick={() => run(() => saveOrganisationAction(org), clearOrg)}>
              {org.id ? 'Save organisation' : 'Create organisation'}</button>
            {org.id ? <button type="button" className={btn} onClick={() => setOrg({ id: '', legalName: '', gstin: '', pan: '' })}>New instead</button> : null}
          </div>
        ) : <p className="text-sm text-muted">Read-only — needs identity.tenants.manage.</p>}
      </section>

      <section className={sec} aria-label="Regions">
        <h3 className={head}>Regions</h3>
        <SectionError state={data.errors.regions} what="Regions" />
        <Rows>{data.regions.map((r) => (
          <Row key={r.id}>
            <span><strong className="text-white">{r.name}</strong>
              <span className="ml-2 text-slate-400">{r.code} · {orgName(r.organisationId)}</span></span>
            {canStores ? <button type="button" className={btn} onClick={() =>
              setRegion({ id: r.id, organisationId: r.organisationId, code: r.code, name: r.name })}>Edit</button> : null}
          </Row>))}</Rows>
        {canStores ? (
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-3">
            <F label="Organisation"><select className={input} value={region.organisationId} disabled={Boolean(region.id)}
              onChange={(e) => setRegion({ ...region, organisationId: e.target.value })}>
              <option value="">Choose organisation</option>
              {data.organisations.map((o) => <option key={o.id} value={o.id}>{o.legalName ?? o.id}</option>)}
            </select></F>
            <F label="Code"><input className={input} value={region.code} disabled={Boolean(region.id)}
              onChange={(e) => setRegion({ ...region, code: e.target.value })} /></F>
            <F label="Name"><input className={input} value={region.name}
              onChange={(e) => setRegion({ ...region, name: e.target.value })} /></F>
            <button type="button" className={btn} disabled={busy}
              onClick={() => run(() => saveRegionAction(region), clearRegion)}>
              {region.id ? 'Save region' : 'Create region'}</button>
            {region.id ? <button type="button" className={btn} onClick={() => setRegion({ id: '', organisationId: '', code: '', name: '' })}>New instead</button> : null}
          </div>
        ) : <p className="text-sm text-muted">Read-only — needs identity.stores.manage.</p>}
      </section>

      <section className={sec} aria-label="Stores">
        <h3 className={head}>Stores ({stores.length} of {data.stores.length})</h3>
        <SectionError state={data.errors.stores} what="Stores" />
        <Rows>{stores.map((s) => (
          <Row key={s.id}>
            <span><strong className="text-white">{s.name}</strong>
              <span className="ml-2 text-slate-400">{s.code} · {s.storeType} · {regionName(s.regionId)} · {s.status}</span></span>
            {canStores ? <button type="button" className={btn} onClick={() =>
              setStore({ id: s.id, regionId: s.regionId ?? '', code: s.code, name: s.name, storeType: s.storeType })}>Edit</button> : null}
          </Row>))}</Rows>
        {canStores ? (
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-4">
            <F label="Code"><input className={input} value={store.code} disabled={Boolean(store.id)}
              onChange={(e) => setStore({ ...store, code: e.target.value })} /></F>
            <F label="Name"><input className={input} value={store.name}
              onChange={(e) => setStore({ ...store, name: e.target.value })} /></F>
            <F label="Type"><select className={input} value={store.storeType}
              onChange={(e) => setStore({ ...store, storeType: e.target.value })}>
              <option value="RETAIL">RETAIL</option><option value="HEAD_OFFICE">HEAD_OFFICE</option>
              <option value="WAREHOUSE">WAREHOUSE</option></select></F>
            <F label="Region"><select className={input} value={store.regionId}
              onChange={(e) => setStore({ ...store, regionId: e.target.value })}>
              <option value="">No region</option>
              {data.regions.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
            </select></F>
            <button type="button" className={btn} disabled={busy}
              onClick={() => run(() => saveStoreAction(store), clearStore)}>
              {store.id ? 'Save store' : 'Create store'}</button>
            {store.id ? <button type="button" className={btn} onClick={() => setStore({ id: '', regionId: '', code: '', name: '', storeType: 'RETAIL' })}>New instead</button> : null}
          </div>
        ) : <p className="text-sm text-muted">Read-only — needs identity.stores.manage.</p>}
      </section>

      <section className={sec} aria-label="Registers">
        <h3 className={head}>Registers / tills ({registers.length} of {data.registers.length})</h3>
        <SectionError state={data.errors.registers} what="Registers" />
        <Rows>{registers.map((r) => (
          <Row key={r.id}>
            <span><strong className="text-white">{r.name}</strong>
              <span className="ml-2 text-slate-400">{r.code} · {storeName(r.storeId)} · opening ₹{r.openingCash} · {r.status}</span></span>
            {canStores ? <button type="button" className={btn} onClick={() =>
              setRegister({ id: r.id, storeId: r.storeId, code: r.code, name: r.name, openingCash: String(r.openingCash) })}>Edit</button> : null}
          </Row>))}</Rows>
        {canStores ? (
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-4">
            <F label="Store"><select className={input} value={register.storeId} disabled={Boolean(register.id)}
              onChange={(e) => setRegister({ ...register, storeId: e.target.value })}>
              <option value="">Choose store</option>
              {data.stores.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
            </select></F>
            <F label="Code"><input className={input} value={register.code} disabled={Boolean(register.id)}
              onChange={(e) => setRegister({ ...register, code: e.target.value })} /></F>
            <F label="Name"><input className={input} value={register.name}
              onChange={(e) => setRegister({ ...register, name: e.target.value })} /></F>
            <F label="Opening cash ₹"><input type="number" min={0} step="any" className={input} value={register.openingCash}
              onChange={(e) => setRegister({ ...register, openingCash: e.target.value })} /></F>
            <button type="button" className={btn} disabled={busy}
              onClick={() => run(() => saveRegisterAction(register), clearRegister)}>
              {register.id ? 'Save register' : 'Create register'}</button>
            {register.id ? <button type="button" className={btn} onClick={() => setRegister({ id: '', storeId: '', code: '', name: '', openingCash: '0' })}>New instead</button> : null}
          </div>
        ) : <p className="text-sm text-muted">Read-only — needs identity.stores.manage.</p>}
      </section>

      <section className={sec} aria-label="Approval limits">
        <h3 className={head}>Approval limits</h3>
        <SectionError state={data.errors.approvalLimits} what="Approval limits" />
        <Rows>{data.approvalLimits.map((l) => (
          <Row key={l.id}>
            <span><strong className="text-white">{roleName(l.roleId)}</strong>
              <span className="ml-2 text-slate-400">{l.documentType} · up to {l.maxAmount === null ? 'unlimited' : `₹${l.maxAmount}`}
                {l.requiresChecker ? ' · checker required' : ''}</span></span>
            {canLimits ? <button type="button" className={btn} onClick={() =>
              setLimit({ id: l.id, roleId: l.roleId, documentType: l.documentType, maxAmount: l.maxAmount === null ? '' : String(l.maxAmount), requiresChecker: l.requiresChecker })}>Edit</button> : null}
          </Row>))}</Rows>
        {canLimits ? (
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-4">
            <F label="Role"><select className={input} value={limit.roleId} disabled={Boolean(limit.id)}
              onChange={(e) => setLimit({ ...limit, roleId: e.target.value })}>
              <option value="">Choose role</option>
              {data.roles.map((r) => <option key={r.id} value={r.id}>{r.label}</option>)}
            </select></F>
            <F label="Document type"><input className={input} value={limit.documentType} disabled={Boolean(limit.id)}
              placeholder="PURCHASE_ORDER" onChange={(e) => setLimit({ ...limit, documentType: e.target.value })} /></F>
            <F label="Max amount ₹ (empty = unlimited)"><input type="number" min={0} step="any" className={input} value={limit.maxAmount}
              onChange={(e) => setLimit({ ...limit, maxAmount: e.target.value })} /></F>
            <label className="flex min-h-[44px] items-center gap-2 text-sm text-slate-300">
              <input type="checkbox" checked={limit.requiresChecker}
                onChange={(e) => setLimit({ ...limit, requiresChecker: e.target.checked })} />
              Checker required
            </label>
            <button type="button" className={btn} disabled={busy}
              onClick={() => run(() => saveApprovalLimitAction(limit), clearLimit)}>
              {limit.id ? 'Save limit' : 'Create limit'}</button>
            {limit.id ? <button type="button" className={btn} onClick={() => setLimit({ id: '', roleId: '', documentType: '', maxAmount: '', requiresChecker: true })}>New instead</button> : null}
          </div>
        ) : <p className="text-sm text-muted">Read-only — needs identity.approval-limits.manage.</p>}
      </section>

      <section className={sec} aria-label="Data scopes">
        <h3 className={head}>Data scopes</h3>
        <SectionError state={data.errors.dataScopes} what="Data scopes" />
        <Rows>{data.dataScopes.map((s) => (
          <Row key={s.id}>
            <span><strong className="text-white">{userName(s.userId)}</strong>
              <span className="ml-2 text-slate-400">{s.scopeType} · {s.scopeType === 'STORE' ? storeName(s.scopeId) : s.scopeId}</span></span>
            {canPlatform ? <button type="button" className={btn} disabled={busy}
              onClick={() => run(() => revokeScopeAction(s.id))}>Revoke</button> : null}
          </Row>))}</Rows>
        {data.dataScopes.length === 0 ? <p className="mb-3 text-sm text-slate-400">No data scopes granted.</p> : null}
        {canPlatform ? (
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-3">
            <F label="Person"><select className={input} value={scope.userId}
              onChange={(e) => setScope({ ...scope, userId: e.target.value })}>
              <option value="">Choose person</option>
              {data.users.map((u) => <option key={u.id} value={u.id}>{u.label}</option>)}
            </select></F>
            <F label="Scope type"><select className={input} value={scope.scopeType}
              onChange={(e) => setScope({ ...scope, scopeType: e.target.value, scopeId: '' })}>
              <option value="STORE">STORE</option><option value="REGION">REGION</option>
              <option value="ORGANISATION">ORGANISATION</option></select></F>
            <F label="Scope"><select className={input} value={scope.scopeId}
              onChange={(e) => setScope({ ...scope, scopeId: e.target.value })}>
              <option value="">Choose scope</option>
              {(scope.scopeType === 'STORE' ? data.stores.map((s) => ({ id: s.id, label: s.name }))
                : scope.scopeType === 'REGION' ? data.regions.map((r) => ({ id: r.id, label: r.name }))
                : data.organisations.map((o) => ({ id: o.id, label: o.legalName ?? o.id })))
                .map((o) => <option key={o.id} value={o.id}>{o.label}</option>)}
            </select></F>
            <button type="button" className={btn} disabled={busy}
              onClick={() => run(() => grantScopeAction(scope), clearScope)}>Grant scope</button>
          </div>
        ) : <p className="text-sm text-muted">Read-only — needs platform.config.manage.</p>}
      </section>

      <section className={sec} aria-label="Approval delegate and cancel">
        <h3 className={head}>Pending approvals — delegate / cancel</h3>
        <SectionError state={data.errors.requests} what="Approval requests" />
        <Rows>{data.requests.map((r) => (
          <Row key={r.id}>
            <span><strong className="text-white">{r.documentType} {r.documentId}</strong>
              <span className="ml-2 text-slate-400">₹{r.amount} · step {r.currentStep}/{r.totalSteps}
                {r.delegateToUserId ? ` · delegated to ${userName(r.delegateToUserId)}` : ''}
                {r.isOverdue ? ' · OVERDUE' : ''}</span></span>
            <span className="flex flex-wrap items-center gap-2">
              {canApprove ? (<>
                <label className="text-xs text-slate-400">
                  <span className="sr-only">Delegate {r.documentId} to</span>
                  <select className={input} value={delegateTo[r.id] ?? ''}
                    onChange={(e) => setDelegateTo({ ...delegateTo, [r.id]: e.target.value })}>
                    <option value="">Delegate to…</option>
                    {data.users.map((u) => <option key={u.id} value={u.id}>{u.label}</option>)}
                  </select>
                </label>
                <button type="button" className={btn} disabled={busy || !delegateTo[r.id]}
                  onClick={() => run(() => delegateApprovalAction(r.id, delegateTo[r.id] ?? ''))}>Delegate</button>
              </>) : null}
              <button type="button" className={btn} disabled={busy}
                onClick={() => { if (window.confirm(`Cancel approval for ${r.documentType} ${r.documentId}?`)) void run(() => cancelApprovalAction(r.id)); }}>
                Cancel request</button>
            </span>
          </Row>))}</Rows>
        {data.requests.length === 0 ? <p className="text-sm text-slate-400">No pending approval requests.</p> : null}
      </section>

      <section className={sec} aria-label="Numbering gaps">
        <h3 className={head}>Numbering series gaps</h3>
        <SectionError state={data.errors.numberingGaps} what="Numbering gaps" />
        {data.numberingGaps.length === 0
          ? <p className="text-sm text-slate-400">No gaps reported — every allocated block is accounted for.</p>
          : <Rows>{data.numberingGaps.map((g) => (
            <Row key={g.allocationId}>
              <span><strong className="text-white">{g.documentType}</strong>
                <span className="ml-2 text-slate-400">{g.periodKey} · numbers {g.gapFrom}–{g.gapTo} unused
                  {g.deviceRef ? ` · device ${g.deviceRef}` : ''}</span></span>
            </Row>))}</Rows>}
      </section>

      <section className={sec} aria-label="Platform audit">
        <h3 className={head}>Platform audit (latest)</h3>
        <SectionError state={data.errors.platformAudit} what="Platform audit" />
        {data.platformAudit.length === 0
          ? <p className="text-sm text-slate-400">No platform config changes recorded yet.</p>
          : <Rows>{data.platformAudit.map((a) => (
            <Row key={a.id}>
              <span><strong className="text-white">{a.action}</strong>
                <span className="ml-2 text-slate-400">{a.entityType} · {a.entityKey} · {new Date(a.createdAt).toLocaleString('en-IN')}</span></span>
            </Row>))}</Rows>}
        <p className="text-sm text-muted">Full search + pagination: <a className="text-teal-300 underline" href="/app/audit">Audit &amp; history</a>.</p>
      </section>
    </div>
  );
}
