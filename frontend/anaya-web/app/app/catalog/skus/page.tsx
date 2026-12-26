// Products (route /app/catalog/skus). Live-first: the list comes from
// Catalog 5002 with server-side ?search=. Demo products stand in ONLY
// when the backend is unreachable AND demo is explicitly opted in
// (ANAYA_DEMO=1) — a 401/403/5xx is an honest error state with no
// products shown, never demo dressed as truth. Masters (brands/
// categories/units) follow the same rule: live data or empty, never
// demo rows mixed into a live screen. Writes need catalog.write.
// A product needs an existing category and unit — the form only offers
// the ones that exist. Prices do NOT live here — a SKU has no price;
// prices live in Pricing.
import { Suspense } from 'react';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import SkuManager from '@/components/catalog/SkuManager';
import SearchForm from '@/components/catalog/SearchForm';
import ListPager from '@/components/ui/ListPager';
import { parsePage } from '@/lib/list-utils';
import { DemoBadge } from '@/components/catalog/shared';
import {
  getDemoBrands,
  getDemoCategories,
  getDemoSkus,
  getDemoUoms,
} from '@/components/catalog/demo-catalog';
import { getSkus } from '@/lib/api';
import { getSessionUser } from '@/lib/auth';
import { listBrands, listCategories, listUoms } from '@/lib/catalog-api';
import { config } from '@/lib/config';
import { hasPermission } from '@/lib/session';

export default function SkusPage({
  searchParams,
}: {
  searchParams: Promise<{ q?: string | string[]; page?: string | string[] }>;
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
  searchParams: Promise<{ q?: string | string[]; page?: string | string[] }>;
}) {
  await io();
  const sp = await searchParams;
  const q = typeof sp.q === 'string' ? sp.q.trim() : '';
  const page = parsePage(sp.page);
  const session = await getSessionUser();
  const canWrite = hasPermission(session, 'catalog.write');

  const probe = await getSkus(q === '' ? undefined : q, page, 20);
  const live = probe.live;
  const demo = !live && probe.kind === 'unreachable' && config.demoOptIn;

  const skus = live
    ? (probe.data?.items ?? [])
    : demo
      ? getDemoSkus().filter((s) => {
          if (q === '') return true;
          const needle = q.toLowerCase();
          return (
            s.name.toLowerCase().includes(needle) ||
            s.skuCode.toLowerCase().includes(needle) ||
            (s.barcode ?? '').toLowerCase().includes(needle)
          );
        })
      : [];

  const [brandsResult, categoriesResult, uomsResult] = live
    ? await Promise.all([listBrands(1, 100), listCategories(1, 100), listUoms(1, 100)])
    : [null, null, null];

  const brands = live
    ? (brandsResult?.data?.items ?? [])
    : demo
      ? getDemoBrands()
      : [];
  const categories = live
    ? (categoriesResult?.data?.items ?? [])
    : demo
      ? getDemoCategories()
      : [];
  const uoms = live
    ? (uomsResult?.data?.items ?? [])
    : demo
      ? getDemoUoms()
      : [];
  const mastersFailed =
    live &&
    [brandsResult, categoriesResult, uomsResult].some((r) => r && !r.live);

  return (
    <div>
      {demo && <DemoBadge />}
      <PageHeader
        eyebrow="Catalog · Master data"
        title="Products"
        subtitle="One row per sellable or makeable product. Create a category and a unit first — a product cannot exist without them."
      />
      {!live && !demo ? (
        <p
          role="alert"
          className="mb-4 rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200"
        >
          {probe.kind === 'unreachable'
            ? 'The server is unreachable — products are unknown, not empty. No demo products are shown.'
            : probe.kind === 'forbidden'
              ? 'You do not have permission to view products (catalog.read).'
              : probe.kind === 'unauthenticated'
                ? 'Your sign-in has expired — log in again.'
                : `Products could not be loaded (status ${probe.status}).`}
        </p>
      ) : null}
      {mastersFailed ? (
        <p
          role="alert"
          className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200"
        >
          Some masters (brands, categories or units) could not be loaded,
          so the product form may offer fewer choices than exist. No demo
          masters are mixed in.
        </p>
      ) : null}
      <SearchForm q={q} placeholder="Search products by code or name…" clearHref="/app/catalog/skus" />
      {live ? (
        <ListPager base="/app/catalog/skus" params={{ q: q || undefined }}
          page={page} total={probe.data?.total ?? 0} pageSize={20} label="Products" />
      ) : null}
      <SkuManager
        mode={demo ? 'demo' : 'live'}
        skus={skus}
        categories={categories}
        brands={brands}
        uoms={uoms}
        canWrite={canWrite}
      />
    </div>
  );
}
