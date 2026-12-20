// Admin / domain-config screens (Slice 11, S-E11.16/S-E11.17): templates,
// feature flags, labels, numbering, approvals, workflows, reference codes,
// calendar/periods, custom attributes, tax preview, pricing rules + quote,
// stock policy, tenant KPIs. Live-first; page shows honest unreachable state.
'use client';

import { useState, useTransition } from 'react';
import { useRouter } from 'next/navigation';

import {
  labelFor, nextNumberPreview, workflowStates,
  type ApprovalChain, type ApprovalRequest, type AttributeDefinition, type Calendar,
  type EffectiveConfig, type FiscalPeriod, type NumberingSeries, type PricingRule,
  type ReferenceCode, type StockPolicy, type Template, type TenantKpi, type Workflow,
} from '@/lib/platform-shared';
import {
  allocateAction, applyTemplateAction, calendarAction, computeKpiAction,
  createAttributeAction, createChainAction, createKpiAction, createPricingRuleAction,
  createSeriesAction, createWorkflowAction, decideAction, generatePeriodsAction,
  hsnRateAction, periodStatusAction, quoteAction, stockPolicyAction, taxPreviewAction,
  toggleFlagAction, upsertLabelAction, upsertReferenceAction, upsertSettingAction,
  type AdminActionResult,
} from './actions';

const inputClass =
  'rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn =
  'rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';
const sectionClass = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const headingClass = 'mb-3 text-base font-semibold text-ink-strong';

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
};

export default function AdminClient({ data }: { data: AdminData }) {
  const router = useRouter();
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [, startTransition] = useTransition();
  const canManage = data.permissions.includes('platform.config.manage');
  const canApprove = data.permissions.includes('platform.approval.act');
  const [settingKey, setSettingKey] = useState('');
  const [settingValue, setSettingValue] = useState('');
  const [labelKey, setLabelKey] = useState('store');
  const [labelValue, setLabelValue] = useState('');
  const [docType, setDocType] = useState('');
  const [prefix, setPrefix] = useState('');
  const [chainDoc, setChainDoc] = useState('PURCHASE_ORDER');
  const [chainMin, setChainMin] = useState('50000');
  const [attrCode, setAttrCode] = useState('');
  const [attrLabel, setAttrLabel] = useState('');
  const [hsn, setHsn] = useState('');
  const [taxAmount, setTaxAmount] = useState('1180');
  const [interState, setInterState] = useState(false);
  const [ruleCode, setRuleCode] = useState('');
  const [ruleValue, setRuleValue] = useState('10');
  const [quoteSku, setQuoteSku] = useState('');
  const [quotePrice, setQuotePrice] = useState('1000');
  const [kpiCode, setKpiCode] = useState('');
  const [kpiFormula, setKpiFormula] = useState('');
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
  return (
    <div>
      {error && <div role="alert" className="mb-4 rounded-lg border border-red-500 bg-red-500/10 px-4 py-2 text-sm font-semibold text-red-300">{error}</div>}
      {note && <div role="status" className="mb-4 rounded-lg border border-teal-500 bg-teal-500/10 px-4 py-2 text-sm font-semibold text-teal-300">{note}</div>}
      {!canManage && <p className="mb-4 text-sm text-slate-400">Read-only: platform.config.manage is required to change configuration.</p>}

      <section className={sectionClass} aria-label="Industry templates">
        <h2 className={headingClass}>Industry templates</h2>
        <p className="mb-3 text-sm text-slate-400">
          Retail is the default seed. Applying a template seeds missing settings, labels,
          numbering, reference codes and workflows only — tenant edits are preserved.
          Templates are configuration data, not vertical functionality claims.
        </p>
        <div className="flex flex-wrap gap-2">
          {data.templates.map((t) => (
            <button key={t.code} type="button" className={btn} disabled={!canManage}
              onClick={() => run(() => applyTemplateAction(t.code), `${t.name} applied`)}>
              {t.name}{t.isApplied ? ' ✓' : ''}
            </button>
          ))}
          {data.templates.length === 0 && <span className="text-sm text-slate-400">No templates loaded (backend unreachable or no permission).</span>}
        </div>
      </section>

      <section className={sectionClass} aria-label="Feature flags and settings">
        <h2 className={headingClass}>Feature flags &amp; tenant settings</h2>
        <div className="mb-3 flex flex-wrap gap-2">
          {flags.map(([key, on]) => (
            <button key={key} type="button" className={btn} disabled={!canManage}
              onClick={() => run(() => toggleFlagAction(key, !on), 'Flag updated')}>
              {key}: {on ? 'ON' : 'OFF'}
            </button>
          ))}
          {flags.length === 0 && <span className="text-sm text-slate-400">No flags yet — apply the Retail template.</span>}
        </div>
        <div className="flex flex-wrap gap-2">
          <input aria-label="Setting key" className={inputClass} placeholder="setting.key" value={settingKey} onChange={(e) => setSettingKey(e.target.value)} />
          <input aria-label="Setting value" className={inputClass} placeholder="value" value={settingValue} onChange={(e) => setSettingValue(e.target.value)} />
          <button type="button" className={btn} disabled={!canManage || !settingKey}
            onClick={() => run(() => upsertSettingAction({ key: settingKey, valueType: 'STRING', value: settingValue }), 'Setting saved')}>
            Save setting
          </button>
        </div>
        <div className="mt-3 flex flex-wrap items-center gap-2">
          <span className="text-sm text-slate-400">
            Terminology: {labelFor(data.config, 'store', 'Store')} / {labelFor(data.config, 'sku', 'SKU')} / {labelFor(data.config, 'customer', 'Customer')}
          </span>
          <input aria-label="Label key" className={inputClass} value={labelKey} onChange={(e) => setLabelKey(e.target.value)} />
          <input aria-label="Label value" className={inputClass} placeholder="Shop" value={labelValue} onChange={(e) => setLabelValue(e.target.value)} />
          <button type="button" className={btn} disabled={!canManage || !labelValue}
            onClick={() => run(() => upsertLabelAction(labelKey, labelValue), 'Label saved')}>
            Save label
          </button>
        </div>
      </section>

      <section className={sectionClass} aria-label="Numbering series">
        <h2 className={headingClass}>Document numbering</h2>
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.series.map((s) => (
            <li key={s.id} className="flex flex-wrap items-center gap-2">
              <span>{s.documentType}: next {nextNumberPreview(s)} ({s.resetPolicy})</span>
              <button type="button" className={btn} disabled={!canManage}
                onClick={() => run(() => allocateAction(s.documentType), 'Allocated')}>Allocate</button>
            </li>
          ))}
          {data.series.length === 0 && <li className="text-slate-400">No series yet — apply a template or create one.</li>}
        </ul>
        <div className="flex flex-wrap gap-2">
          <input aria-label="Document type" className={inputClass} placeholder="DOCUMENT_TYPE" value={docType} onChange={(e) => setDocType(e.target.value)} />
          <input aria-label="Prefix" className={inputClass} placeholder="DOC/{FY}/" value={prefix} onChange={(e) => setPrefix(e.target.value)} />
          <button type="button" className={btn} disabled={!canManage || !docType}
            onClick={() => run(() => createSeriesAction({ documentType: docType, prefix }), 'Series created')}>
            Create series
          </button>
        </div>
      </section>

      <section className={sectionClass} aria-label="Approvals" id="approvals">
        <h2 className={headingClass}>Approval chains &amp; pending requests</h2>
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.chains.map((c) => (
            <li key={c.id}>{c.documentType} ≥ ₹{c.minAmount} · {c.mode} · {c.steps.length} step(s) · SLA {c.slaHours}h</li>
          ))}
          {data.chains.length === 0 && <li className="text-slate-400">No chains configured — requests fall back to single-step manager approval.</li>}
        </ul>
        <div className="mb-3 flex flex-wrap gap-2">
          <input aria-label="Chain document type" className={inputClass} value={chainDoc} onChange={(e) => setChainDoc(e.target.value)} />
          <input aria-label="Chain minimum amount" className={inputClass} value={chainMin} onChange={(e) => setChainMin(e.target.value)} />
          <button type="button" className={btn} disabled={!canManage}
            onClick={() => run(() => createChainAction({ documentType: chainDoc, minAmount: Number(chainMin) || 0, mode: 'ORDERED' }), 'Chain created')}>
            Create chain
          </button>
        </div>
        <ul className="space-y-2 text-sm text-slate-300">
          {data.requests.map((r) => (
            <li key={r.id} className="flex flex-wrap items-center gap-2">
              <span>{r.documentType} {r.documentId} · ₹{r.amount} · step {r.currentStep}/{r.totalSteps}{r.isOverdue ? ' · OVERDUE' : ''}</span>
              <button type="button" className={btn} disabled={!canApprove}
                onClick={() => run(() => decideAction(r.id, 'APPROVE'), 'Approved')}>Approve</button>
              <button type="button" className={btn} disabled={!canApprove}
                onClick={() => run(() => decideAction(r.id, 'REJECT'), 'Rejected')}>Reject</button>
            </li>
          ))}
          {data.requests.length === 0 && <li className="text-slate-400">No pending approval requests.</li>}
        </ul>
      </section>

      <section className={sectionClass} aria-label="Workflows and reference codes">
        <h2 className={headingClass}>Workflows &amp; reference codes</h2>
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.workflows.map((w) => (
            <li key={w.id}>{w.documentType} v{w.versionNo} {w.status}: {workflowStates(w.definitionJson).join(' → ')}</li>
          ))}
          {data.workflows.length === 0 && <li className="text-slate-400">No workflows yet — apply a template.</li>}
        </ul>
        <button type="button" className={btn} disabled={!canManage}
          onClick={() => run(() => createWorkflowAction('PURCHASE_ORDER',
            '{"states":["DRAFT","PENDING_APPROVAL","APPROVED","RECEIVED","CLOSED","CANCELLED"],"initial":"DRAFT","transitions":[{"from":"DRAFT","to":"PENDING_APPROVAL"},{"from":"PENDING_APPROVAL","to":"APPROVED","requiredFields":["approverId"]},{"from":"APPROVED","to":"RECEIVED"},{"from":"RECEIVED","to":"CLOSED"}]}'),
            'Workflow version created')}>
          Add PO workflow version
        </button>
        <p className="mt-3 text-sm text-slate-400">
          Reference codes: {data.referenceCodes.map((r) => `${r.listCode}:${r.code}`).join(', ') || 'none yet'}
        </p>
        <button type="button" className={`${btn} mt-2`} disabled={!canManage}
          onClick={() => run(() => upsertReferenceAction('RETURN_REASON', 'SIZE_ISSUE', 'Size issue'), 'Reference code saved')}>
          Add RETURN_REASON:SIZE_ISSUE
        </button>
      </section>

      <section className={sectionClass} aria-label="Calendar and periods">
        <h2 className={headingClass}>Tenant calendar &amp; fiscal periods</h2>
        <p className="mb-3 text-sm text-slate-300">
          {data.calendar
            ? `FY starts month ${data.calendar.fiscalYearStartMonth} · ${data.calendar.currencyCode} · ${data.calendar.timeZoneId} · current FY ${data.calendar.currentFiscalYear} · lock ${data.calendar.periodLockDate ?? 'none'}`
            : 'Calendar not loaded (defaults: Apr–Mar, INR, Asia/Kolkata).'}
        </p>
        <div className="flex flex-wrap gap-2">
          <button type="button" className={btn} disabled={!canManage}
            onClick={() => run(() => calendarAction({ fiscalYearStartMonth: 4, currencyCode: 'INR', periodLockDate: null }), 'Calendar saved')}>
            Save India calendar (Apr–Mar, INR)
          </button>
          <button type="button" className={btn} disabled={!canManage}
            onClick={() => run(() => generatePeriodsAction(new Date().getFullYear()), 'Periods generated')}>
            Generate fiscal periods
          </button>
        </div>
        <ul className="mt-3 space-y-1 text-sm text-slate-300">
          {data.periods.slice(0, 12).map((p) => (
            <li key={p.id} className="flex flex-wrap items-center gap-2">
              <span>{p.code} {p.startsOn} → {p.endsOn} · {p.status}</span>
              {p.status === 'OPEN' && (
                <button type="button" className={btn} disabled={!canManage}
                  onClick={() => run(() => periodStatusAction(p.id, 'CLOSED'), 'Period closed')}>Close</button>
              )}
            </li>
          ))}
        </ul>
      </section>

      <section className={sectionClass} aria-label="Custom attributes and tax">
        <h2 className={headingClass}>Custom attributes &amp; tax engine</h2>
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.attributes.map((a) => (
            <li key={a.id}>{a.entityType}.{a.code} ({a.dataType}){a.isRequired ? ' required' : ''} — {a.label}</li>
          ))}
          {data.attributes.length === 0 && <li className="text-slate-400">No custom attributes defined.</li>}
        </ul>
        <div className="mb-3 flex flex-wrap gap-2">
          <input aria-label="Attribute code" className={inputClass} placeholder="fabric" value={attrCode} onChange={(e) => setAttrCode(e.target.value)} />
          <input aria-label="Attribute label" className={inputClass} placeholder="Fabric" value={attrLabel} onChange={(e) => setAttrLabel(e.target.value)} />
          <button type="button" className={btn} disabled={!canManage || !attrCode}
            onClick={() => run(() => createAttributeAction({ entityType: 'SKU', code: attrCode, label: attrLabel || attrCode, dataType: 'TEXT', isRequired: false }), 'Attribute defined')}>
            Define SKU attribute
          </button>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <input aria-label="HSN code" className={inputClass} placeholder="HSN" value={hsn} onChange={(e) => setHsn(e.target.value)} />
          <input aria-label="Amount" className={inputClass} value={taxAmount} onChange={(e) => setTaxAmount(e.target.value)} />
          <label className="flex items-center gap-1 text-sm text-slate-300">
            <input type="checkbox" checked={interState} onChange={(e) => setInterState(e.target.checked)} /> Inter-state (IGST)
          </label>
          <button type="button" className={btn} disabled={!hsn}
            onClick={() => run(() => taxPreviewAction(hsn, Number(taxAmount) || 0, interState), 'Tax preview')}>
            Preview tax
          </button>
          <button type="button" className={btn} disabled={!canManage || !hsn}
            onClick={() => run(() => hsnRateAction({ hsnCode: hsn, gstRate: 18, effectiveFrom: new Date().toISOString().slice(0, 10) }), 'Tenant HSN rate saved')}>
            Set tenant rate 18% from today
          </button>
        </div>
      </section>

      <section className={sectionClass} aria-label="Pricing rules">
        <h2 className={headingClass}>Pricing rules &amp; basket quote</h2>
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.pricingRules.map((r) => (
            <li key={r.id}>{r.code} {r.ruleType} {r.value} · priority {r.priority} · {r.stackable ? 'stackable' : 'exclusive'} · {r.status}</li>
          ))}
          {data.pricingRules.length === 0 && <li className="text-slate-400">No pricing rules yet.</li>}
        </ul>
        <div className="mb-3 flex flex-wrap gap-2">
          <input aria-label="Rule code" className={inputClass} placeholder="FEST10" value={ruleCode} onChange={(e) => setRuleCode(e.target.value)} />
          <input aria-label="Rule percent" className={inputClass} value={ruleValue} onChange={(e) => setRuleValue(e.target.value)} />
          <button type="button" className={btn} disabled={!canManage || !ruleCode}
            onClick={() => run(() => createPricingRuleAction({ code: ruleCode, ruleType: 'PERCENT_OFF', value: Number(ruleValue) || 0, stackable: true, couponCode: null }), 'Rule created')}>
            Create stackable % rule
          </button>
        </div>
        <div className="flex flex-wrap gap-2">
          <input aria-label="Quote SKU id" className={inputClass} placeholder="SKU id (guid)" value={quoteSku} onChange={(e) => setQuoteSku(e.target.value)} />
          <input aria-label="Quote unit price" className={inputClass} value={quotePrice} onChange={(e) => setQuotePrice(e.target.value)} />
          <button type="button" className={btn} disabled={!quoteSku}
            onClick={() => run(() => quoteAction({ skuId: quoteSku, qty: 1, unitPrice: Number(quotePrice) || 0, couponCodes: [] }), 'Quote')}>
            Quote basket (explain)
          </button>
        </div>
      </section>

      <section className={sectionClass} aria-label="Stock policy and tenant KPIs">
        <h2 className={headingClass}>Stock policy &amp; tenant KPIs</h2>
        <p className="mb-3 text-sm text-slate-300">
          {data.stockPolicies.length
            ? data.stockPolicies.map((p) => `${p.skuId ? 'SKU' : 'Tenant default'}: ${p.pickPolicy}, batch ${p.batchTracked ? 'on' : 'off'}, serial ${p.serialTracked ? 'on' : 'off'}, expiry alert ${p.expiryAlertDays}d`).join(' · ')
            : 'Default policy: FEFO, batch-tracked, expiry blocks sale.'}
        </p>
        <div className="mb-3 flex flex-wrap gap-2">
          {['FEFO', 'FIFO', 'LIFO'].map((policy) => (
            <button key={policy} type="button" className={btn} disabled={!canManage}
              onClick={() => run(() => stockPolicyAction({ pickPolicy: policy, serialTracked: false }), 'Policy saved')}>
              Tenant pick: {policy}
            </button>
          ))}
        </div>
        <ul className="mb-3 space-y-1 text-sm text-slate-300">
          {data.tenantKpis.map((k) => <li key={k.id}>{k.code}: {k.formula}</li>)}
          {data.tenantKpis.length === 0 && <li className="text-slate-400">No tenant KPIs defined.</li>}
        </ul>
        <div className="flex flex-wrap gap-2">
          <input aria-label="KPI code" className={inputClass} placeholder="MY_KPI" value={kpiCode} onChange={(e) => setKpiCode(e.target.value)} />
          <input aria-label="KPI formula" className={inputClass} placeholder="K08.netSales / K08.billCount" value={kpiFormula} onChange={(e) => setKpiFormula(e.target.value)} />
          <button type="button" className={btn} disabled={!canManage || !kpiCode || !kpiFormula}
            onClick={() => run(() => createKpiAction({ code: kpiCode, name: kpiCode, formula: kpiFormula }), 'KPI defined')}>
            Define KPI
          </button>
          <input aria-label="KPI period" className={inputClass} placeholder="2026-12" value={kpiPeriod} onChange={(e) => setKpiPeriod(e.target.value)} />
          <button type="button" className={btn} disabled={!kpiCode || !kpiPeriod}
            onClick={() => run(() => computeKpiAction(kpiCode, kpiPeriod), 'Computed')}>
            Compute
          </button>
        </div>
      </section>
    </div>
  );
}
