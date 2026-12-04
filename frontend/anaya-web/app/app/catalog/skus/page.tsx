// Products (route /app/catalog/skus). Live-first: the list comes from
// Catalog 5002 with server-side ?search=; when the gateway is unreachable
// the demo products render with the badge and the search filters them.
// A product needs an existing category and unit — the form only offers
// the ones that exist. Prices do NOT live here — a SKU has no price;
// prices live in Pricing.
import { Suspense } from 'react';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import SkuManager from '@/components/catalog/SkuManager';
import SearchForm from '@/components/catalog/SearchForm';
import { DemoBadge } from '@/components/catalog/shared';
import {
  getDemoBrands,
  getDemoCategories,
  getDemoSkus,
  getDemoUoms,
} from '@/components/catalog/demo-catalog';
import { getSkus } from '@/lib/api';
import { listBrands, listCategories, listUoms } from '@/lib/catalog-api';

export default function SkusPage({
  searchParams,
}: {
  searchParams: Promise<{ q?: string | string[] }>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading products…</p>}>
      <SkusContent searchParams={searchParams} />
    </Suspense>
  );
}

async function SkusContent({
  searchParams,
}: {
  searchParams: Promise<{ q?: string | string[] }>;
}) {
  await io();
  const sp = await searchParams;
  const q = typeof sp.q === 'string' ? sp.q.trim() : '';

  const probe = await getSkus(q === '' ? undefined : q, 1, 100);
  const live = probe.live;

  const skus = live
    ? (probe.data?.items ?? [])
    : getDemoSkus().filter((s) => {
        if (q === '') return true;
        const needle = q.toLowerCase();
        return (
          s.name.toLowerCase().includes(needle) ||
          s.skuCode.toLowerCase().includes(needle)
        );
      });

  const [brandsResult, categoriesResult, uomsResult] = live
    ? await Promise.all([listBrands(1, 100), listCategories(1, 100), listUoms(1, 100)])
    : [null, null, null];

  const brands = live ? (brandsResult?.data?.items ?? []) : getDemoBrands();
  const categories = live
    ? (categoriesResult?.data?.items ?? [])
    : getDemoCategories();
  const uoms = live ? (uomsResult?.data?.items ?? []) : getDemoUoms();

  return (
    <div>
      {!live && <DemoBadge />}
      <PageHeader
        eyebrow="Catalog · Master data"
        title="Products"
        subtitle="One row per sellable or makeable product. Create a category and a unit first — a product cannot exist without them."
      />
      <SearchForm q={q} placeholder="Search products by code or name…" clearHref="/app/catalog/skus" />
      <SkuManager
        mode={live ? 'live' : 'demo'}
        skus={skus}
        categories={categories}
        brands={brands}
        uoms={uoms}
      />
    </div>
  );
}
