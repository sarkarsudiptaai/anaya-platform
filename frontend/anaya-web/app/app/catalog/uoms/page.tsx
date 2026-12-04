// Units of measure (route /app/catalog/uoms). Live-first; search filters
// the fetched page by code or name — the UoMs endpoint has no
// server-side search.
import { Suspense } from 'react';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import UomManager from '@/components/catalog/UomManager';
import SearchForm from '@/components/catalog/SearchForm';
import { DemoBadge } from '@/components/catalog/shared';
import { getDemoUoms } from '@/components/catalog/demo-catalog';
import { listUoms } from '@/lib/catalog-api';

export default function UomsPage({
  searchParams,
}: {
  searchParams: Promise<{ q?: string | string[] }>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading units…</p>}>
      <UomsContent searchParams={searchParams} />
    </Suspense>
  );
}

async function UomsContent({
  searchParams,
}: {
  searchParams: Promise<{ q?: string | string[] }>;
}) {
  await io();
  const sp = await searchParams;
  const q = typeof sp.q === 'string' ? sp.q.trim() : '';

  const probe = await listUoms(1, 100);
  const live = probe.live;
  const all = live ? (probe.data?.items ?? []) : getDemoUoms();
  const needle = q.toLowerCase();
  const uoms =
    needle === ''
      ? all
      : all.filter(
          (u) =>
            u.name.toLowerCase().includes(needle) ||
            u.code.toLowerCase().includes(needle),
        );

  return (
    <div>
      {!live && <DemoBadge />}
      <PageHeader
        eyebrow="Catalog · Master data"
        title="Units of measure"
        subtitle="Pieces, kilograms — how a product is counted. A base unit stands alone; any other unit converts to one."
      />
      <SearchForm q={q} placeholder="Search units by code or name…" clearHref="/app/catalog/uoms" />
      <UomManager mode={live ? 'live' : 'demo'} uoms={uoms} />
    </div>
  );
}
