// Categories master (route /app/catalog/categories). Live-first; search
// filters the fetched page by code or name — the categories endpoint has
// no server-side search.
import { Suspense } from 'react';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import CategoryManager from '@/components/catalog/CategoryManager';
import SearchForm from '@/components/catalog/SearchForm';
import { DemoBadge } from '@/components/catalog/shared';
import { getDemoCategories } from '@/components/catalog/demo-catalog';
import { listCategories } from '@/lib/catalog-api';

export default function CategoriesPage({
  searchParams,
}: {
  searchParams: Promise<{ q?: string | string[] }>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading categories…</p>}>
      <CategoriesContent searchParams={searchParams} />
    </Suspense>
  );
}

async function CategoriesContent({
  searchParams,
}: {
  searchParams: Promise<{ q?: string | string[] }>;
}) {
  await io();
  const sp = await searchParams;
  const q = typeof sp.q === 'string' ? sp.q.trim() : '';

  const probe = await listCategories(1, 100);
  const live = probe.live;
  const all = live ? (probe.data?.items ?? []) : getDemoCategories();
  const needle = q.toLowerCase();
  const categories =
    needle === ''
      ? all
      : all.filter(
          (c) =>
            c.name.toLowerCase().includes(needle) ||
            c.code.toLowerCase().includes(needle),
        );

  return (
    <div>
      {!live && <DemoBadge />}
      <PageHeader
        eyebrow="Catalog · Master data"
        title="Categories"
        subtitle="How products are grouped. A category can sit under a parent; its code never changes after creation."
      />
      <SearchForm q={q} placeholder="Search categories by code or name…" clearHref="/app/catalog/categories" />
      <CategoryManager mode={live ? 'live' : 'demo'} categories={categories} />
    </div>
  );
}
