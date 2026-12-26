// Admin / domain-config screens (Slice 11, S-E11.16/S-E11.17). Forms are
// prefilled from current values and every sent field is entered/shown —
// no hardcoded resets (calendar, stock policy, HSN rate, chain steps…).
// Per-section error states instead of empty-list masking.
'use client';

import { useState, useTransition, type ReactNode } from 'react';
import { useRouter } from 'next/navigation';

import {
  labelFor, nextNumberPreview, workflowStates,
  type ApprovalChain, type ApprovalRequest, type AttributeDefinition, type Calendar,
  type EffectiveConfig, type FiscalPeriod, type NumberingSeries, type PricingRule,
  type ReferenceCode, type StockPolicy, type Template, type TenantKpi, type Workflow,
} from '@/lib/platform-shared';
import type { SectionState } from '@/lib/section-state';
import SectionError from '@/components/ui/SectionError';
import {
  allocateAction, applyTemplateAction, calendarAction, computeKpiAction,
  createAttributeAction, createChainAction, createKpiAction, createPricingRuleAction,
  createSeriesAction, createWorkflowAction, decideAction, generatePeriodsAction,
  hsnRateAction, periodStatusAction, quoteAction, stockPolicyAction, taxPreviewAction,
  toggleFlagAction, upsertLabelAction, upsertReferenceAction, upsertSettingAction,
  type AdminActionResult,
} from './actions';

const inputClass =
  'min-h-[44px] rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn =
  'min-h-[44px] rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';
const sectionClass = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const headingClass = 'mb-3 text-base font-semibold text-ink-strong';
const n = (v: string) => (v.trim() === '' ? NaN : Number(v));

function Field({ label, children }: { label: string; children: ReactNode }) {
  return <label className="flex flex-col gap-1 text-xs text-slate-400">{label}{children}</label>;
}
function Check({ label, checked, onChange }: {
  label: string; checked: boolean; onChange: (v: boolean) => void;
}) {
  return (
    <label className="flex min-h-[44px] items-center gap-1 text-sm text-slate-300">
      <input type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} />
      {label}
    </label>
  );
}

export type AdminData = {
  config: EffectiveConfig | null;
  templates: Template[];
  series: NumberingSeries[];
  chains: ApprovalChain[];
  requests: ApprovalRequest[];
  workflows: Workflow[];
  referenceCodes: ReferenceCode[];
  calendar: Calendar | null;
  periods: FiscalPeriod[];
  attributes: AttributeDefinition[];
  pricingRules: PricingRule[];
  stockPolicies: StockPolicy[];
  tenantKpis: TenantKpi[];
  permissions: string[];
  errors: Record<string, SectionState>;
};

export default function AdminClient({ data }: { data: AdminData }) {
  const router = useRouter();
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [, startTransition] = useTransition();
  const canManage = data.permissions.includes('platform.config.manage');
  const canApprove = data.permissions.includes('platform.approval.act');
  const tenantPolicy = data.stockPolicies.find((p) => p.isTenantDefault || !p.skuId);

  // Settings / labels
  const [setting, setSetting] = useState({ key: '', category: 'GENERAL', valueType: 'STRING', value: '', storeId: '', isFeatureFlag: false, description: '' });
  const [labelKey, setLabelKey] = useState(''); const [labelLocale, setLabelLocale] = useState('en');
  const [labelValue, setLabelValue] = useState('');
  // Numbering
  const [series, setSeries] = useState({ documentType: '', storeId: '', prefix: '', suffix: '', padding: '6', resetPolicy: 'FISCAL_YEAR', offlineBlockSize: '50', startAt: '1' });
  const [allocCount, setAllocCount] = useState('1'); const [allocPurpose, setAllocPurpose] = useState('ISSUE');
  // Approvals
  const [chain, setChain] = useState({ documentType: '', minAmount: '', maxAmount: '', mode: 'ORDERED', slaHours: '', stepsText: '' });
  const [decideReason, setDecideReason] = useState('');
  // Workflows / reference codes
  const [wfDoc, setWfDoc] = useState(''); const [wfJson, setWfJson] = useState('');
  const [wfActivate, setWfActivate] = useState(true);
  const [ref, setRef] = useState({ listCode: '', code: '', label: '', sortOrder: '0' });
  // Calendar prefilled from current tenant calendar (no silent reset)
  const [cal, setCal] = useState({
    fiscalYearStartMonth: String(data.calendar?.fiscalYearStartMonth ?? ''),
    currencyCode: data.calendar?.currencyCode ?? '',
    roundingPlaces: String(data.calendar?.roundingPlaces ?? ''),
    roundingMode: data.calendar?.roundingMode ?? 'HALF_UP',
    timeZoneId: data.calendar?.timeZoneId ?? '',
    languageCode: data.calendar?.languageCode ?? '',
    periodLockDate: data.calendar?.periodLockDate ?? '',
  });
  const [genYear, setGenYear] = useState('');
  // Attributes / tax
  const [attr, setAttr] = useState({ entityType: 'SKU', code: '', label: '', dataType: 'TEXT', isRequired: false, isSearchable: true, enumValuesText: '', sortOrder: '0' });
  const [hsn, setHsn] = useState(''); const [taxAmount, setTaxAmount] = useState('');
  const [interState, setInterState] = useState(false);
  const [hsnRate, setHsnRate] = useState({ gstRate: '', cessRate: '0', effectiveFrom: '', effectiveTo: '', reason: '' });
  // Pricing
  const [rule, setRule] = useState({ code: '', name: '', ruleType: 'PERCENT_OFF', priority: '', stackable: true, exclusivityGroup: '', skuId: '', categoryId: '', minQty: '', thresholdAmount: '', value: '', maxDiscountAmount: '', buyQty: '', getQty: '', couponCode: '', validFrom: '', validTo: '', activate: true });
  const [quote, setQuote] = useState({ skuId: '', categoryId: '', qty: '1', unitPrice: '', couponCodesText: '' });
  // Stock policy prefilled from tenant default (no silent reset)
  const [policy, setPolicy] = useState({
    skuId: '', batchTracked: tenantPolicy?.batchTracked ?? true,
    serialTracked: tenantPolicy?.serialTracked ?? false,
    pickPolicy: tenantPolicy?.pickPolicy ?? 'FEFO',
    expiryAlertDays: String(tenantPolicy?.expiryAlertDays ?? ''),
    expiryBlockSale: tenantPolicy?.expiryBlockSale ?? true,
    recallTraceEnabled: tenantPolicy?.recallTraceEnabled ?? true,
  });
  // KPIs
  const [kpi, setKpi] = useState({ code: '', name: '', formula: '', dimensionsText: '', unit: '', exportSchedule: '' });
  const [kpiPeriod, setKpiPeriod] = useState('');

  function run(work: () => Promise<AdminActionResult>, okNote: string) {
    setError(null); setNote(null);
    startTransition(async () => {
      const result = await work();
      if (!result.ok) { setError(result.error ?? 'Something went wrong.'); return; }
      setNote(result.note ?? okNote);
      if (result.numbers?.length) setNote(`Allocated ${result.numbers.join(', ')}`);
      if (result.tax) setNote(result.tax.explain);
      if (result.quote) setNote(`${result.quote.explain} Net ₹${result.quote.netTotal}`);
      router.refresh();
    });
  }

  const flags = Object.entries(data.config?.featureFlags ?? {});
  const settingByKey = new Map((data.config?.settings ?? []).map((s) => [s.key, s]));
  return (
    <div>
      {error && <div role="alert" className="mb-4 rounded-lg border border-red-500 bg-red-500/10 px-4 py-2 text-sm font-semibold text-red-300">{error}</div>}
      {note && <div role="status" className="mb-4 rounded-lg border border-teal-500 bg-teal-500/10 px-4 py-2 text-sm font-semibold text-teal-300">{note}</div>}
      {!canManage && <p className="mb-4 text-sm text-slate-400">Read-only: platform.config.manage is required to change configuration.</p>}

      <section className={sectionClass} aria-label="Industry templates">
        <h2 className={headingClass}>Industry templates</h2>
        <SectionError state={data.errors.templates} what="Industry templates" />
        <p className="mb-3 text-sm text-slate-400">
          Retail is the default seed. Applying a template seeds missing settings, labels,
          numbering, reference codes and workflows only — tenant edits are preserved.
        </p>
        <div className="flex flex-wrap gap-2">
          {data.templates.map((t) => (
            <button key={t.code} type="button" className={btn} disabled={!canManage}
              onClick={() => run(() => applyTemplateAction(t.code), `${t.name} applied`)}>
              {t.name}{t.isApplied ? ' ✓' : ''}
            </button>
          ))}
          {data.templates.length === 0 && <span className="text-sm text-slate-400">No templates loaded.</span>}
        </div>
      </section>

      <section className={sectionClass} aria-label="Feature flags and settings">
        <h2 className={headingClass}>Feature flags &amp; tenant settings</h2>
        <SectionError state={data.errors.config} what="Effective configuration" />
        <div className="mb-3 flex flex-wrap gap-2">
          {flags.map(([key, on]) => (
            <button key={key} type="button" className={btn} disabled={!canManage}
              onClick={() => run(() => toggleFlagAction(key, !on, settingByKey.get(key)), 'Flag updated')}>
              {key}: {on ? 'ON' : 'OFF'}
            </button>
          ))}
          {flags.length === 0 && <span className="text-sm text-slate-400">No flags yet — apply the Retail template.</span>}
        </div>
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {(data.config?.settings ?? []).map((s) => (
            <li key={s.id} className="flex flex-wrap items-center gap-2">
              <span>{s.key} = {s.value} ({s.valueType}, {s.category})</span>
              <button type="button" className={btn} disabled={!canManage} onClick={() => setSetting({
                key: s.key, category: s.category, valueType: s.valueType, value: s.value,
                storeId: s.storeId ?? '', isFeatureFlag: s.isFeatureFlag,
                description: s.description ?? '',
              })}>Edit</button>
            </li>
          ))}
        </ul>
        <div className="flex flex-wrap items-end gap-2">
          <Field label="Key"><input className={inputClass} value={setting.key} onChange={(e) => setSetting({ ...setting, key: e.target.value })} /></Field>
          <Field label="Category"><input className={inputClass} value={setting.category} onChange={(e) => setSetting({ ...setting, category: e.target.value })} /></Field>
          <Field label="Value type"><select className={inputClass} value={setting.valueType} onChange={(e) => setSetting({ ...setting, valueType: e.target.value })}>
            <option>STRING</option><option>BOOL</option><option>INT</option><option>DECIMAL</option><option>JSON</option></select></Field>
          <Field label="Value"><input className={inputClass} value={setting.value} onChange={(e) => setSetting({ ...setting, value: e.target.value })} /></Field>
          <Field label="Store id (optional)"><input className={inputClass} value={setting.storeId} onChange={(e) => setSetting({ ...setting, storeId: e.target.value })} /></Field>
          <Field label="Description"><input className={inputClass} value={setting.description} onChange={(e) => setSetting({ ...setting, description: e.target.value })} /></Field>
          <Check label="Feature flag" checked={setting.isFeatureFlag} onChange={(v) => setSetting({ ...setting, isFeatureFlag: v })} />
          <button type="button" className={btn} disabled={!canManage || !setting.key}
            onClick={() => run(() => upsertSettingAction(setting), 'Setting saved')}>Save setting</button>
        </div>
        <div className="mt-3 flex flex-wrap items-end gap-2">
          <span className="text-sm text-slate-400">
            Terminology: {labelFor(data.config, 'store', 'Store')} / {labelFor(data.config, 'sku', 'SKU')} / {labelFor(data.config, 'customer', 'Customer')}
          </span>
          <Field label="Label key"><input className={inputClass} value={labelKey} onChange={(e) => setLabelKey(e.target.value)} /></Field>
          <Field label="Locale"><input className={inputClass} value={labelLocale} onChange={(e) => setLabelLocale(e.target.value)} /></Field>
          <Field label="Label value"><input className={inputClass} value={labelValue} onChange={(e) => setLabelValue(e.target.value)} /></Field>
          <button type="button" className={btn} disabled={!canManage || !labelKey || !labelValue}
            onClick={() => run(() => upsertLabelAction(labelKey, labelLocale, labelValue), 'Label saved')}>
            Save label</button>
        </div>
      </section>

      <section className={sectionClass} aria-label="Numbering series">
        <h2 className={headingClass}>Document numbering</h2>
        <SectionError state={data.errors.series} what="Numbering series" />
        <div className="mb-3 flex flex-wrap items-end gap-2">
          <Field label="Allocate count"><input className={inputClass} inputMode="numeric" value={allocCount} onChange={(e) => setAllocCount(e.target.value)} /></Field>
          <Field label="Purpose"><input className={inputClass} value={allocPurpose} onChange={(e) => setAllocPurpose(e.target.value)} /></Field>
        </div>
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.series.map((s) => (
            <li key={s.id} className="flex flex-wrap items-center gap-2">
              <span>{s.documentType}: next {nextNumberPreview(s)} ({s.resetPolicy}, padding {s.padding})</span>
              <button type="button" className={btn} disabled={!canManage}
                onClick={() => run(() => allocateAction(s.documentType, n(allocCount), allocPurpose, s.storeId ?? ''), 'Allocated')}>
                Allocate</button>
            </li>
          ))}
          {data.series.length === 0 && <li className="text-slate-400">No series yet — apply a template or create one.</li>}
        </ul>
        <div className="flex flex-wrap items-end gap-2">
          <Field label="Document type"><input className={inputClass} value={series.documentType} onChange={(e) => setSeries({ ...series, documentType: e.target.value })} /></Field>
          <Field label="Store id (optional)"><input className={inputClass} value={series.storeId} onChange={(e) => setSeries({ ...series, storeId: e.target.value })} /></Field>
          <Field label="Prefix"><input className={inputClass} placeholder="DOC/{FY}/" value={series.prefix} onChange={(e) => setSeries({ ...series, prefix: e.target.value })} /></Field>
          <Field label="Suffix"><input className={inputClass} value={series.suffix} onChange={(e) => setSeries({ ...series, suffix: e.target.value })} /></Field>
          <Field label="Padding"><input className={inputClass} inputMode="numeric" value={series.padding} onChange={(e) => setSeries({ ...series, padding: e.target.value })} /></Field>
          <Field label="Reset policy"><select className={inputClass} value={series.resetPolicy} onChange={(e) => setSeries({ ...series, resetPolicy: e.target.value })}>
            <option>FISCAL_YEAR</option><option>MONTHLY</option><option>NEVER</option></select></Field>
          <Field label="Offline block size"><input className={inputClass} inputMode="numeric" value={series.offlineBlockSize} onChange={(e) => setSeries({ ...series, offlineBlockSize: e.target.value })} /></Field>
          <Field label="Start at"><input className={inputClass} inputMode="numeric" value={series.startAt} onChange={(e) => setSeries({ ...series, startAt: e.target.value })} /></Field>
          <button type="button" className={btn} disabled={!canManage || !series.documentType}
            onClick={() => run(() => createSeriesAction({
              ...series, padding: n(series.padding),
              offlineBlockSize: n(series.offlineBlockSize), startAt: n(series.startAt),
            }), 'Series created')}>Create series</button>
        </div>
      </section>

      <section className={sectionClass} aria-label="Approvals" id="approvals">
        <h2 className={headingClass}>Approval chains &amp; pending requests</h2>
        <SectionError state={data.errors.chains} what="Approval chains" />
        <SectionError state={data.errors.requests} what="Approval requests" />
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.chains.map((c) => (
            <li key={c.id}>{c.documentType} ₹{c.minAmount}–{c.maxAmount ?? '∞'} · {c.mode} ·{' '}
              {c.steps.map((s) => s.roleCode ?? s.permissionCode).join(' → ')} · SLA {c.slaHours}h</li>
          ))}
          {data.chains.length === 0 && <li className="text-slate-400">No chains configured — requests fall back to single-step manager approval.</li>}
        </ul>
        <div className="mb-3 flex flex-wrap items-end gap-2">
          <Field label="Document type"><input className={inputClass} value={chain.documentType} onChange={(e) => setChain({ ...chain, documentType: e.target.value })} /></Field>
          <Field label="Min amount"><input className={inputClass} inputMode="decimal" value={chain.minAmount} onChange={(e) => setChain({ ...chain, minAmount: e.target.value })} /></Field>
          <Field label="Max amount (optional)"><input className={inputClass} inputMode="decimal" value={chain.maxAmount} onChange={(e) => setChain({ ...chain, maxAmount: e.target.value })} /></Field>
          <Field label="Mode"><select className={inputClass} value={chain.mode} onChange={(e) => setChain({ ...chain, mode: e.target.value })}>
            <option>ORDERED</option><option>PARALLEL</option></select></Field>
          <Field label="SLA hours"><input className={inputClass} inputMode="numeric" value={chain.slaHours} onChange={(e) => setChain({ ...chain, slaHours: e.target.value })} /></Field>
          <Field label="Steps: roleCode[,permissionCode] per line">
            <textarea className={inputClass} rows={2} placeholder={'STORE_MANAGER,platform.approval.act'}
              value={chain.stepsText} onChange={(e) => setChain({ ...chain, stepsText: e.target.value })} /></Field>
          <button type="button" className={btn} disabled={!canManage}
            onClick={() => run(() => createChainAction({
              ...chain, minAmount: n(chain.minAmount), slaHours: n(chain.slaHours),
            }), 'Chain created')}>Create chain</button>
        </div>
        <Field label="Decision reason (optional)">
          <input className={inputClass} value={decideReason} onChange={(e) => setDecideReason(e.target.value)} /></Field>
        <ul className="mt-2 space-y-2 text-sm text-slate-300">
          {data.requests.map((r) => (
            <li key={r.id} className="flex flex-wrap items-center gap-2">
              <span>{r.documentType} {r.documentId} · ₹{r.amount} · step {r.currentStep}/{r.totalSteps}{r.isOverdue ? ' · OVERDUE' : ''}</span>
              <button type="button" className={btn} disabled={!canApprove}
                onClick={() => run(() => decideAction(r.id, 'APPROVE', decideReason), 'Approved')}>Approve</button>
              <button type="button" className={btn} disabled={!canApprove}
                onClick={() => run(() => decideAction(r.id, 'REJECT', decideReason), 'Rejected')}>Reject</button>
              {!canApprove && <span className="text-xs text-slate-400">Needs platform.approval.act</span>}
            </li>
          ))}
          {data.requests.length === 0 && <li className="text-slate-400">No pending approval requests.</li>}
        </ul>
      </section>

      <section className={sectionClass} aria-label="Workflows and reference codes">
        <h2 className={headingClass}>Workflows &amp; reference codes</h2>
        <SectionError state={data.errors.workflows} what="Workflows" />
        <SectionError state={data.errors.referenceCodes} what="Reference codes" />
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.workflows.map((w) => (
            <li key={w.id} className="flex flex-wrap items-center gap-2">
              <span>{w.documentType} v{w.versionNo} {w.status}: {workflowStates(w.definitionJson).join(' → ')}</span>
              <button type="button" className={btn} disabled={!canManage}
                onClick={() => { setWfDoc(w.documentType); setWfJson(w.definitionJson); }}>
                Load as new version</button>
            </li>
          ))}
          {data.workflows.length === 0 && <li className="text-slate-400">No workflows yet — apply a template.</li>}
        </ul>
        <div className="flex flex-wrap items-end gap-2">
          <Field label="Document type"><input className={inputClass} value={wfDoc} onChange={(e) => setWfDoc(e.target.value)} /></Field>
          <Field label="Definition JSON (states, initial, transitions)">
            <textarea className={inputClass} rows={4} value={wfJson} onChange={(e) => setWfJson(e.target.value)}
              placeholder='{"states":["DRAFT","APPROVED"],"initial":"DRAFT","transitions":[{"from":"DRAFT","to":"APPROVED"}]}' /></Field>
          <Check label="Activate" checked={wfActivate} onChange={setWfActivate} />
          <button type="button" className={btn} disabled={!canManage || !wfDoc || !wfJson}
            onClick={() => run(() => createWorkflowAction(wfDoc, wfJson, wfActivate), 'Workflow version created')}>
            Create workflow version</button>
        </div>
        <ul className="mt-3 space-y-1 text-sm text-slate-300">
          {data.referenceCodes.map((r) => (
            <li key={r.id} className="flex flex-wrap items-center gap-2">
              <span>{r.listCode}:{r.code} — {r.label} (sort {r.sortOrder}){r.isActive ? '' : ' inactive'}</span>
              <button type="button" className={btn} disabled={!canManage}
                onClick={() => setRef({ listCode: r.listCode, code: r.code, label: r.label, sortOrder: String(r.sortOrder) })}>
                Edit</button>
            </li>
          ))}
          {data.referenceCodes.length === 0 && <li className="text-slate-400">No reference codes yet.</li>}
        </ul>
        <div className="mt-2 flex flex-wrap items-end gap-2">
          <Field label="List code"><input className={inputClass} value={ref.listCode} onChange={(e) => setRef({ ...ref, listCode: e.target.value })} /></Field>
          <Field label="Code"><input className={inputClass} value={ref.code} onChange={(e) => setRef({ ...ref, code: e.target.value })} /></Field>
          <Field label="Label"><input className={inputClass} value={ref.label} onChange={(e) => setRef({ ...ref, label: e.target.value })} /></Field>
          <Field label="Sort order"><input className={inputClass} inputMode="numeric" value={ref.sortOrder} onChange={(e) => setRef({ ...ref, sortOrder: e.target.value })} /></Field>
          <button type="button" className={btn} disabled={!canManage}
            onClick={() => run(() => upsertReferenceAction(ref.listCode, ref.code, ref.label, n(ref.sortOrder)), 'Reference code saved')}>
            Save reference code</button>
        </div>
      </section>

      <section className={sectionClass} aria-label="Calendar and periods">
        <h2 className={headingClass}>Tenant calendar &amp; fiscal periods</h2>
        <SectionError state={data.errors.calendar} what="Tenant calendar" />
        <SectionError state={data.errors.periods} what="Fiscal periods" />
        <p className="mb-3 text-sm text-slate-300">
          {data.calendar
            ? `FY starts month ${data.calendar.fiscalYearStartMonth} · ${data.calendar.currencyCode} · ${data.calendar.timeZoneId} · current FY ${data.calendar.currentFiscalYear} · lock ${data.calendar.periodLockDate ?? 'none'}`
            : 'Calendar not loaded — enter values below; nothing is assumed on save.'}
        </p>
        <div className="flex flex-wrap items-end gap-2">
          <Field label="FY start month (1–12)"><input className={inputClass} inputMode="numeric" value={cal.fiscalYearStartMonth} onChange={(e) => setCal({ ...cal, fiscalYearStartMonth: e.target.value })} /></Field>
          <Field label="Currency"><input className={inputClass} value={cal.currencyCode} onChange={(e) => setCal({ ...cal, currencyCode: e.target.value })} /></Field>
          <Field label="Rounding places"><input className={inputClass} inputMode="numeric" value={cal.roundingPlaces} onChange={(e) => setCal({ ...cal, roundingPlaces: e.target.value })} /></Field>
          <Field label="Rounding mode"><select className={inputClass} value={cal.roundingMode} onChange={(e) => setCal({ ...cal, roundingMode: e.target.value })}>
            <option>HALF_UP</option><option>HALF_EVEN</option><option>DOWN</option><option>UP</option></select></Field>
          <Field label="Time zone"><input className={inputClass} value={cal.timeZoneId} onChange={(e) => setCal({ ...cal, timeZoneId: e.target.value })} /></Field>
          <Field label="Language"><input className={inputClass} value={cal.languageCode} onChange={(e) => setCal({ ...cal, languageCode: e.target.value })} /></Field>
          <Field label="Period lock date (optional)"><input type="date" className={inputClass} value={cal.periodLockDate ?? ''} onChange={(e) => setCal({ ...cal, periodLockDate: e.target.value })} /></Field>
          <button type="button" className={btn} disabled={!canManage}
            onClick={() => run(() => calendarAction({
              ...cal, fiscalYearStartMonth: n(cal.fiscalYearStartMonth),
              roundingPlaces: n(cal.roundingPlaces),
              periodLockDate: cal.periodLockDate ?? '',
            }), 'Calendar saved')}>Save calendar</button>
          <Field label="Generate periods for FY starting"><input className={inputClass} inputMode="numeric" placeholder="2026" value={genYear} onChange={(e) => setGenYear(e.target.value)} /></Field>
          <button type="button" className={btn} disabled={!canManage}
            onClick={() => run(() => generatePeriodsAction(n(genYear)), 'Periods generated')}>
            Generate fiscal periods</button>
        </div>
        <ul className="mt-3 space-y-1 text-sm text-slate-300">
          {data.periods.slice(0, 24).map((p) => (
            <li key={p.id} className="flex flex-wrap items-center gap-2">
              <span>{p.code} {p.startsOn} → {p.endsOn} · {p.status}</span>
              {p.status === 'OPEN' && (
                <button type="button" className={btn} disabled={!canManage}
                  onClick={() => run(() => periodStatusAction(p.id, 'CLOSED'), 'Period closed')}>Close</button>
              )}
              {p.status === 'CLOSED' && (
                <button type="button" className={btn} disabled={!canManage}
                  onClick={() => run(() => periodStatusAction(p.id, 'OPEN'), 'Period reopened')}>Reopen</button>
              )}
            </li>
          ))}
          {data.periods.length === 0 && <li className="text-slate-400">No fiscal periods generated yet.</li>}
        </ul>
      </section>

      <section className={sectionClass} aria-label="Custom attributes and tax">
        <h2 className={headingClass}>Custom attributes &amp; tax engine</h2>
        <SectionError state={data.errors.attributes} what="Custom attributes" />
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.attributes.map((a) => (
            <li key={a.id}>{a.entityType}.{a.code} ({a.dataType}){a.isRequired ? ' required' : ''} — {a.label}</li>
          ))}
          {data.attributes.length === 0 && <li className="text-slate-400">No custom attributes defined.</li>}
        </ul>
        <div className="mb-3 flex flex-wrap items-end gap-2">
          <Field label="Entity type"><input className={inputClass} value={attr.entityType} onChange={(e) => setAttr({ ...attr, entityType: e.target.value })} /></Field>
          <Field label="Code"><input className={inputClass} value={attr.code} onChange={(e) => setAttr({ ...attr, code: e.target.value })} /></Field>
          <Field label="Label"><input className={inputClass} value={attr.label} onChange={(e) => setAttr({ ...attr, label: e.target.value })} /></Field>
          <Field label="Data type"><select className={inputClass} value={attr.dataType} onChange={(e) => setAttr({ ...attr, dataType: e.target.value })}>
            <option>TEXT</option><option>NUMBER</option><option>BOOL</option><option>DATE</option><option>ENUM</option></select></Field>
          <Field label="Enum values (comma-separated)"><input className={inputClass} value={attr.enumValuesText} onChange={(e) => setAttr({ ...attr, enumValuesText: e.target.value })} /></Field>
          <Field label="Sort order"><input className={inputClass} inputMode="numeric" value={attr.sortOrder} onChange={(e) => setAttr({ ...attr, sortOrder: e.target.value })} /></Field>
          <Check label="Required" checked={attr.isRequired} onChange={(v) => setAttr({ ...attr, isRequired: v })} />
          <Check label="Searchable" checked={attr.isSearchable} onChange={(v) => setAttr({ ...attr, isSearchable: v })} />
          <button type="button" className={btn} disabled={!canManage || !attr.code}
            onClick={() => run(() => createAttributeAction({ ...attr, sortOrder: n(attr.sortOrder) }), 'Attribute defined')}>
            Define attribute</button>
        </div>
        <div className="flex flex-wrap items-end gap-2">
          <Field label="HSN code"><input className={inputClass} value={hsn} onChange={(e) => setHsn(e.target.value)} /></Field>
          <Field label="Preview amount"><input className={inputClass} inputMode="decimal" value={taxAmount} onChange={(e) => setTaxAmount(e.target.value)} /></Field>
          <Check label="Inter-state (IGST)" checked={interState} onChange={setInterState} />
          <button type="button" className={btn} disabled={!hsn}
            onClick={() => run(() => taxPreviewAction(hsn, n(taxAmount), interState), 'Tax preview')}>
            Preview tax</button>
        </div>
        <div className="mt-3 flex flex-wrap items-end gap-2">
          <Field label="Tenant GST rate %"><input className={inputClass} inputMode="decimal" value={hsnRate.gstRate} onChange={(e) => setHsnRate({ ...hsnRate, gstRate: e.target.value })} /></Field>
          <Field label="Cess rate %"><input className={inputClass} inputMode="decimal" value={hsnRate.cessRate} onChange={(e) => setHsnRate({ ...hsnRate, cessRate: e.target.value })} /></Field>
          <Field label="Effective from"><input type="date" className={inputClass} value={hsnRate.effectiveFrom} onChange={(e) => setHsnRate({ ...hsnRate, effectiveFrom: e.target.value })} /></Field>
          <Field label="Effective to (optional)"><input type="date" className={inputClass} value={hsnRate.effectiveTo} onChange={(e) => setHsnRate({ ...hsnRate, effectiveTo: e.target.value })} /></Field>
          <Field label="Reason"><input className={inputClass} value={hsnRate.reason} onChange={(e) => setHsnRate({ ...hsnRate, reason: e.target.value })} /></Field>
          <button type="button" className={btn} disabled={!canManage || !hsn}
            onClick={() => run(() => hsnRateAction({
              hsnCode: hsn, gstRate: n(hsnRate.gstRate), cessRate: n(hsnRate.cessRate),
              effectiveFrom: hsnRate.effectiveFrom, effectiveTo: hsnRate.effectiveTo,
              reason: hsnRate.reason,
            }), 'Tenant HSN rate saved')}>Save tenant HSN rate</button>
        </div>
      </section>

      <section className={sectionClass} aria-label="Pricing rules">
        <h2 className={headingClass}>Pricing rules &amp; basket quote</h2>
        <SectionError state={data.errors.pricingRules} what="Pricing rules" />
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.pricingRules.map((r) => (
            <li key={r.id} className="flex flex-wrap items-center gap-2">
              <span>{r.code} {r.ruleType} {r.value} · priority {r.priority} · {r.stackable ? 'stackable' : 'exclusive'} · {r.status}</span>
              <button type="button" className={btn} disabled={!canManage} onClick={() => setRule({
                code: r.code, name: r.name, ruleType: r.ruleType, priority: String(r.priority),
                stackable: r.stackable, exclusivityGroup: r.exclusivityGroup ?? '',
                skuId: r.skuId ?? '', categoryId: r.categoryId ?? '',
                minQty: r.minQty != null ? String(r.minQty) : '',
                thresholdAmount: r.thresholdAmount != null ? String(r.thresholdAmount) : '',
                value: String(r.value),
                maxDiscountAmount: r.maxDiscountAmount != null ? String(r.maxDiscountAmount) : '',
                buyQty: r.buyQty != null ? String(r.buyQty) : '',
                getQty: r.getQty != null ? String(r.getQty) : '',
                couponCode: r.couponCode ?? '',
                validFrom: r.validFrom?.slice(0, 16) ?? '', validTo: r.validTo?.slice(0, 16) ?? '',
                activate: r.status === 'ACTIVE',
              })}>Load into form</button>
            </li>
          ))}
          {data.pricingRules.length === 0 && <li className="text-slate-400">No pricing rules yet.</li>}
        </ul>
        <div className="mb-3 flex flex-wrap items-end gap-2">
          <Field label="Code"><input className={inputClass} value={rule.code} onChange={(e) => setRule({ ...rule, code: e.target.value })} /></Field>
          <Field label="Name"><input className={inputClass} value={rule.name} onChange={(e) => setRule({ ...rule, name: e.target.value })} /></Field>
          <Field label="Rule type"><select className={inputClass} value={rule.ruleType} onChange={(e) => setRule({ ...rule, ruleType: e.target.value })}>
            <option>PERCENT_OFF</option><option>AMOUNT_OFF</option><option>THRESHOLD</option>
            <option>BOGO</option><option>BUNDLE</option><option>COUPON_PERCENT</option><option>COUPON_FLAT</option>
          </select></Field>
          <Field label="Value"><input className={inputClass} inputMode="decimal" value={rule.value} onChange={(e) => setRule({ ...rule, value: e.target.value })} /></Field>
          <Field label="Priority"><input className={inputClass} inputMode="numeric" value={rule.priority} onChange={(e) => setRule({ ...rule, priority: e.target.value })} /></Field>
          <Field label="Exclusivity group"><input className={inputClass} value={rule.exclusivityGroup} onChange={(e) => setRule({ ...rule, exclusivityGroup: e.target.value })} /></Field>
          <Field label="SKU id (optional)"><input className={inputClass} value={rule.skuId} onChange={(e) => setRule({ ...rule, skuId: e.target.value })} /></Field>
          <Field label="Category id (optional)"><input className={inputClass} value={rule.categoryId} onChange={(e) => setRule({ ...rule, categoryId: e.target.value })} /></Field>
          <Field label="Min qty"><input className={inputClass} inputMode="decimal" value={rule.minQty} onChange={(e) => setRule({ ...rule, minQty: e.target.value })} /></Field>
          <Field label="Threshold amount"><input className={inputClass} inputMode="decimal" value={rule.thresholdAmount} onChange={(e) => setRule({ ...rule, thresholdAmount: e.target.value })} /></Field>
          <Field label="Max discount"><input className={inputClass} inputMode="decimal" value={rule.maxDiscountAmount} onChange={(e) => setRule({ ...rule, maxDiscountAmount: e.target.value })} /></Field>
          <Field label="Buy qty (BOGO)"><input className={inputClass} inputMode="decimal" value={rule.buyQty} onChange={(e) => setRule({ ...rule, buyQty: e.target.value })} /></Field>
          <Field label="Get qty (BOGO)"><input className={inputClass} inputMode="decimal" value={rule.getQty} onChange={(e) => setRule({ ...rule, getQty: e.target.value })} /></Field>
          <Field label="Coupon code"><input className={inputClass} value={rule.couponCode} onChange={(e) => setRule({ ...rule, couponCode: e.target.value })} /></Field>
          <Field label="Valid from"><input type="datetime-local" className={inputClass} value={rule.validFrom} onChange={(e) => setRule({ ...rule, validFrom: e.target.value })} /></Field>
          <Field label="Valid to"><input type="datetime-local" className={inputClass} value={rule.validTo} onChange={(e) => setRule({ ...rule, validTo: e.target.value })} /></Field>
          <Check label="Stackable" checked={rule.stackable} onChange={(v) => setRule({ ...rule, stackable: v })} />
          <Check label="Activate" checked={rule.activate} onChange={(v) => setRule({ ...rule, activate: v })} />
          <button type="button" className={btn} disabled={!canManage || !rule.code}
            onClick={() => run(() => createPricingRuleAction({
              ...rule, priority: n(rule.priority), value: n(rule.value),
            }), 'Rule created')}>Create pricing rule</button>
        </div>
        <div className="flex flex-wrap items-end gap-2">
          <Field label="Quote SKU id"><input className={inputClass} value={quote.skuId} onChange={(e) => setQuote({ ...quote, skuId: e.target.value })} /></Field>
          <Field label="Quote category id (optional)"><input className={inputClass} value={quote.categoryId} onChange={(e) => setQuote({ ...quote, categoryId: e.target.value })} /></Field>
          <Field label="Qty"><input className={inputClass} inputMode="decimal" value={quote.qty} onChange={(e) => setQuote({ ...quote, qty: e.target.value })} /></Field>
          <Field label="Unit price"><input className={inputClass} inputMode="decimal" value={quote.unitPrice} onChange={(e) => setQuote({ ...quote, unitPrice: e.target.value })} /></Field>
          <Field label="Coupon codes (comma-separated)"><input className={inputClass} value={quote.couponCodesText} onChange={(e) => setQuote({ ...quote, couponCodesText: e.target.value })} /></Field>
          <button type="button" className={btn} disabled={!quote.skuId}
            onClick={() => run(() => quoteAction({
              ...quote, qty: n(quote.qty), unitPrice: n(quote.unitPrice),
            }), 'Quote')}>Quote basket (explain)</button>
        </div>
      </section>

      <section className={sectionClass} aria-label="Stock policy and tenant KPIs">
        <h2 className={headingClass}>Stock policy &amp; tenant KPIs</h2>
        <SectionError state={data.errors.stockPolicies} what="Stock policies" />
        <SectionError state={data.errors.tenantKpis} what="Tenant KPIs" />
        <p className="mb-3 text-sm text-slate-300">
          {data.stockPolicies.length
            ? data.stockPolicies.map((p) => `${p.skuId ? 'SKU' : 'Tenant default'}: ${p.pickPolicy}, batch ${p.batchTracked ? 'on' : 'off'}, serial ${p.serialTracked ? 'on' : 'off'}, expiry alert ${p.expiryAlertDays}d, expiry blocks sale ${p.expiryBlockSale ? 'yes' : 'no'}, recall ${p.recallTraceEnabled ? 'on' : 'off'}`).join(' · ')
            : 'No stock policy loaded — the form below starts from the documented default; review before saving.'}
        </p>
        <div className="mb-3 flex flex-wrap items-end gap-2">
          <Field label="SKU id (empty = tenant default)"><input className={inputClass} value={policy.skuId} onChange={(e) => setPolicy({ ...policy, skuId: e.target.value })} /></Field>
          <Field label="Pick policy"><select className={inputClass} value={policy.pickPolicy} onChange={(e) => setPolicy({ ...policy, pickPolicy: e.target.value })}>
            <option>FEFO</option><option>FIFO</option><option>LIFO</option></select></Field>
          <Field label="Expiry alert days"><input className={inputClass} inputMode="numeric" value={policy.expiryAlertDays} onChange={(e) => setPolicy({ ...policy, expiryAlertDays: e.target.value })} /></Field>
          <Check label="Batch tracked" checked={policy.batchTracked} onChange={(v) => setPolicy({ ...policy, batchTracked: v })} />
          <Check label="Serial tracked" checked={policy.serialTracked} onChange={(v) => setPolicy({ ...policy, serialTracked: v })} />
          <Check label="Expiry blocks sale" checked={policy.expiryBlockSale} onChange={(v) => setPolicy({ ...policy, expiryBlockSale: v })} />
          <Check label="Recall trace" checked={policy.recallTraceEnabled} onChange={(v) => setPolicy({ ...policy, recallTraceEnabled: v })} />
          <button type="button" className={btn} disabled={!canManage}
            onClick={() => run(() => stockPolicyAction({
              ...policy, expiryAlertDays: n(policy.expiryAlertDays),
            }), 'Policy saved')}>Save stock policy</button>
        </div>
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.tenantKpis.map((k) => (
            <li key={k.id} className="flex flex-wrap items-center gap-2">
              <span>{k.code}: {k.formula}{k.unit ? ` (${k.unit})` : ''}</span>
              <button type="button" className={btn} disabled={!canManage} onClick={() => setKpi({
                code: k.code, name: k.name, formula: k.formula,
                dimensionsText: k.dimensions.join(', '), unit: k.unit ?? '',
                exportSchedule: k.exportSchedule ?? '',
              })}>Load into form</button>
            </li>
          ))}
          {data.tenantKpis.length === 0 && <li className="text-slate-400">No tenant KPIs defined.</li>}
        </ul>
        <div className="flex flex-wrap items-end gap-2">
          <Field label="KPI code"><input className={inputClass} value={kpi.code} onChange={(e) => setKpi({ ...kpi, code: e.target.value })} /></Field>
          <Field label="Name"><input className={inputClass} value={kpi.name} onChange={(e) => setKpi({ ...kpi, name: e.target.value })} /></Field>
          <Field label="Formula"><input className={inputClass} placeholder="K08.netSales / K08.billCount" value={kpi.formula} onChange={(e) => setKpi({ ...kpi, formula: e.target.value })} /></Field>
          <Field label="Dimensions (comma-separated)"><input className={inputClass} value={kpi.dimensionsText} onChange={(e) => setKpi({ ...kpi, dimensionsText: e.target.value })} /></Field>
          <Field label="Unit"><input className={inputClass} value={kpi.unit} onChange={(e) => setKpi({ ...kpi, unit: e.target.value })} /></Field>
          <Field label="Export schedule"><input className={inputClass} value={kpi.exportSchedule} onChange={(e) => setKpi({ ...kpi, exportSchedule: e.target.value })} /></Field>
          <button type="button" className={btn} disabled={!canManage || !kpi.code || !kpi.formula}
            onClick={() => run(() => createKpiAction(kpi), 'KPI defined')}>Define KPI</button>
          <Field label="Compute period"><input className={inputClass} placeholder="2026-12" value={kpiPeriod} onChange={(e) => setKpiPeriod(e.target.value)} /></Field>
          <button type="button" className={btn} disabled={!kpi.code || !kpiPeriod}
            onClick={() => run(() => computeKpiAction(kpi.code, kpiPeriod), 'Computed')}>Compute</button>
        </div>
      </section>
    </div>
  );
}
