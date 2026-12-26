// Admin / domain-config — Slice 11 (S-E11.16/S-E11.17). Live-first through
// the Gateway; honest unreachable state, no demo figures.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import AdminClient from '@/components/admin/AdminClient';
import MastersClient from '@/components/admin/MastersClient';
import {
  getCalendar, getEffectiveConfig, listApprovalChains, listApprovalRequests,
  listAttributes, listFiscalPeriods, listNumberingSeries, listPricingRules,
  listDataScopes, listNumberingGaps, listPlatformAudit,
  listReferenceCodes, listStockPolicies, listTemplates, listTenantKpis, listWorkflows,
} from '@/lib/platform-api';
import {
  listApprovalLimits, listOrganisations, listRegions, listRegisters,
  listRoles, listStores, listUsers,
} from '@/lib/identity-api';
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
  const [organisations, regions, stores, registers, approvalLimits,
    dataScopes, platformAudit, numberingGaps, users, roles] = await Promise.all([
    listOrganisations(), listRegions(), listStores(), listRegisters(),
    listApprovalLimits(), listDataScopes(), listPlatformAudit(1, 20),
    listNumberingGaps(), listUsers(), listRoles(),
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
      <MastersClient data={{
        organisations: organisations.data?.items ?? [],
        regions: regions.data?.items ?? [],
        stores: stores.data?.items ?? [],
        registers: registers.data?.items ?? [],
        approvalLimits: approvalLimits.data?.items ?? [],
        dataScopes: dataScopes.data ?? [],
        platformAudit: platformAudit.data?.items ?? [],
        numberingGaps: numberingGaps.data ?? [],
        requests: requests.data?.items ?? [],
        users: (users.data?.items ?? []).map((u) => ({
          id: u.id, label: u.fullName ? `${u.fullName} (${u.email})` : u.email,
        })),
        roles: (roles.data?.items ?? []).map((r) => ({ id: r.id, label: `${r.name} (${r.code})` })),
        permissions,
        errors: {
          organisations: sectionStateOf(organisations),
          regions: sectionStateOf(regions),
          stores: sectionStateOf(stores),
          registers: sectionStateOf(registers),
          approvalLimits: sectionStateOf(approvalLimits),
          dataScopes: sectionStateOf(dataScopes),
          platformAudit: sectionStateOf(platformAudit),
          numberingGaps: sectionStateOf(numberingGaps),
          requests: sectionStateOf(requests),
        },
      }} />
    </div>
  );
}
