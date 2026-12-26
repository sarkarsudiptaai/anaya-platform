// Customers & loyalty — Slice 10 Part B (S-E11.5). Live-first through
// the Gateway; honest unreachable state, no demo figures.
import { Suspense } from 'react';
import OperationsPanel from '@/components/operations/OperationsPanel';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import CustomersClient from '@/components/customers/CustomersClient';
import {
  listCampaigns, listCoupons, listCustomers, listSegments,
} from '@/lib/customer-api';
import { getSessionUser } from '@/lib/auth';
import ListPager from '@/components/ui/ListPager';
import { parsePage } from '@/lib/list-utils';
import { hasPermission } from '@/lib/session';

export default function CustomersPage({
  searchParams,
}: {
  searchParams: Promise<{ search?: string; page?: string }>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading customers…</p>}>
      <CustomersContent searchParams={searchParams} />
    </Suspense>
  );
}

async function CustomersContent({
  searchParams,
}: {
  searchParams: Promise<{ search?: string; page?: string }>;
}) {
  await io();
  const { search = '', page: pageRaw } = await searchParams;
  const page = parsePage(pageRaw);
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  const [customers, segments, campaigns, coupons] = await Promise.all([
    listCustomers(search || undefined, page, 20),
    listSegments(), listCampaigns(), listCoupons(),
  ]);
  const live = customers.live;
  // Effective permissions incl. legacy implication, for UI gating only;
  // services enforce the same rules.
  const effective = [...permissions];
  for (const p of ['customer.quick-create', 'customer.consent.write',
    'customer.loyalty.redeem', 'customer.coupon.redeem',
    'customer.credit.transact']) {
    if (hasPermission(session, p) && !effective.includes(p)) effective.push(p);
  }
  return (
    <div>
      <PageHeader
        title="Customers & loyalty"
        subtitle="Phone-first identity, points, udhaar, consent, campaigns and coupons."
      />
      {!live && (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          {customers.kind === 'forbidden'
            ? 'You do not have permission to view customers (customer.read).'
            : 'Backend unreachable — no figures shown rather than demo numbers.'}
        </div>
      )}
      <CustomersClient
        customers={customers.data?.items ?? []}
        customersError={customers.live ? null
          : { kind: customers.kind, status: customers.status }}
        segments={segments.data?.items ?? []}
        segmentsError={segments.live ? null
          : { kind: segments.kind, status: segments.status }}
        campaigns={campaigns.data?.items ?? []}
        campaignsError={campaigns.live ? null
          : { kind: campaigns.kind, status: campaigns.status }}
        coupons={coupons.data?.items ?? []}
        couponsError={coupons.live ? null
          : { kind: coupons.kind, status: coupons.status }}
        permissions={effective}
        search={search}
      />
      <ListPager base="/app/customers" params={{ search: search || undefined }}
        page={page} total={customers.data?.total ?? 0} pageSize={20} label="Customers" />
      <OperationsPanel area="customer" permissions={effective} />
    </div>
  );
}
