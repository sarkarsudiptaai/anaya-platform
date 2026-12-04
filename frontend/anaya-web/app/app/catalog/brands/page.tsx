// Brands master (route /app/catalog/brands). Live-first: the list comes
// from Catalog 5002; when the gateway is unreachable the demo brands
// render with the badge. Search filters the fetched page by name — the
// brands endpoint has no server-side search.
import { Suspense } from 'react';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import BrandManager from '@/components/catalog/BrandManager';
import SearchForm from '@/components/catalog/SearchForm';
import { DemoBadge } from '@/components/catalog/shared';
import { getDemoBrands } from '@/components/catalog/demo-catalog';
import { listBrands } from '@/lib/catalog-api';

export default function BrandsPage({
  searchParams,
}: {
  searchParams: Promise<{ q?: string | string[] }>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading brands…</p>}>
      <BrandsContent searchParams={searchParams} />
    </Suspense>
  );
}

async function BrandsContent({
  searchParams,
}: {
  searchParams: Promise<{ q?: string | string[] }>;
}) {
  await io();
  const sp = await searchParams;
  const q = typeof sp.q === 'string' ? sp.q.trim() : '';

  const probe = await listBrands(1, 100);
  const live = probe.live;
  const all = live ? (probe.data?.items ?? []) : getDemoBrands();
  const needle = q.toLowerCase();
  const brands =
    needle === ''
      ? all
      : all.filter((b) => b.name.toLowerCase().includes(needle));

  return (
    <div>
      {!live && <DemoBadge />}
      <PageHeader
        eyebrow="Catalog · Master data"
        title="Brands"
        subtitle="Who makes the product. A brand name is unique — the services refuse a duplicate."
      />
      <SearchForm q={q} placeholder="Search brands by name…" clearHref="/app/catalog/brands" />
      <BrandManager mode={live ? 'live' : 'demo'} brands={brands} />
    </div>
  );
}
