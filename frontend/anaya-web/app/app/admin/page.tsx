// Admin / domain-config — Slice 11 (S-E11.16/S-E11.17). Live-first through
// the Gateway; honest unreachable state, no demo figures.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import AdminClient from '@/components/admin/AdminClient';
import {
  getCalendar, getEffectiveConfig, listApprovalChains, listApprovalRequests,
  listAttributes, listFiscalPeriods, listNumberingSeries, listPricingRules,
  listReferenceCodes, listStockPolicies, listTemplates, listTenantKpis, listWorkflows,
} from '@/lib/platform-api';
import { getSessionUser } from '@/lib/auth';
import { sectionStateOf } from '@/lib/section-state';

export default function AdminPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading administration…</p>}>
      <AdminContent />
    </Suspense>
  );
}

async function AdminContent() {
  await io();
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  const [config, templates, series, chains, requests, workflows, referenceCodes,
    calendar, periods, attributes, pricingRules, stockPolicies, tenantKpis] = await Promise.all([
    getEffectiveConfig(), listTemplates(), listNumberingSeries(), listApprovalChains(),
    listApprovalRequests(), listWorkflows(), listReferenceCodes(), getCalendar(),
    listFiscalPeriods(), listAttributes(), listPricingRules(), listStockPolicies(),
    listTenantKpis(),
  ]);
  return (
    <div>
      <PageHeader
        title="Administration & domain configuration"
        subtitle="Templates, feature flags, numbering, approvals, workflows, calendar, attributes, tax and pricing engines — one build, configured per tenant. Each section reports its own load error."
      />
      <AdminClient data={{
        config: config.data,
        templates: templates.data ?? [],
        series: series.data?.items ?? [],
        chains: chains.data ?? [],
        requests: requests.data?.items ?? [],
        workflows: workflows.data ?? [],
        referenceCodes: referenceCodes.data ?? [],
        calendar: calendar.data,
        periods: periods.data ?? [],
        attributes: attributes.data ?? [],
        pricingRules: pricingRules.data?.items ?? [],
        stockPolicies: stockPolicies.data ?? [],
        tenantKpis: tenantKpis.data?.items ?? [],
        permissions,
        errors: {
          config: sectionStateOf(config), templates: sectionStateOf(templates),
          series: sectionStateOf(series), chains: sectionStateOf(chains),
          requests: sectionStateOf(requests), workflows: sectionStateOf(workflows),
          referenceCodes: sectionStateOf(referenceCodes),
          calendar: sectionStateOf(calendar), periods: sectionStateOf(periods),
          attributes: sectionStateOf(attributes),
          pricingRules: sectionStateOf(pricingRules),
          stockPolicies: sectionStateOf(stockPolicies),
          tenantKpis: sectionStateOf(tenantKpis),
        },
      }} />
    </div>
  );
}
