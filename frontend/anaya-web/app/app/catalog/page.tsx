// Catalog hub (route /app/catalog) — one card per master with its count,
// plus Slice B editors: HSN/tax slabs (search + pagination), barcode
// register, variant groups/matrix.
// Prices do NOT live here — a SKU has no price; prices live in Pricing.
import { Suspense } from 'react';
import Link from 'next/link';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import CatalogExtras from '@/components/catalog/CatalogExtras';
import { getSessionUser } from '@/lib/auth';
import { hasPermission } from '@/lib/session';
import { getSkus } from '@/lib/api';
import {
  listBrands,
  listCategories,
  listHsnMasters,
  listTaxSlabs,
  listUoms,
} from '@/lib/catalog-api';
import {
  getDemoBrands,
  getDemoCategories,
  getDemoSkus,
  getDemoUoms,
} from '@/components/catalog/demo-catalog';
import { DemoBadge } from '@/components/catalog/shared';

function MasterCard({
  href,
  title,
  count,
  note,
}: {
  href: string;
  title: string;
  count: number;
  note: string;
}) {
  return (
    <Link
      href={href}
      className="block rounded-lg border border-panel-border bg-panel px-4 py-3 no-underline"
    >
      <p className="m-0 text-lg font-bold text-ink-strong">{title}</p>
      <p className="m-0 mt-1 text-2xl font-bold text-accent-soft">{count}</p>
      <p className="m-0 mt-1 text-sm text-muted">{note}</p>
    </Link>
  );
}

export default function CatalogHubPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading the catalog…</p>}>
      <CatalogHubContent />
    </Suspense>
  );
}

async function CatalogHubContent() {
  await io();
  const probe = await listBrands(1, 1);
  const live = probe.live;

  const [brands, categories, uoms, skus, slabs, hsn] = live
    ? await Promise.all([
        listBrands(1, 1),
        listCategories(1, 1),
        listUoms(1, 1),
        getSkus(undefined, 1, 100),
        listTaxSlabs(1, 20),
        listHsnMasters(1, 20),
      ])
    : [null, null, null, null, null, null];

  const counts = live
    ? {
        brands: brands?.data?.total ?? 0,
        categories: categories?.data?.total ?? 0,
        uoms: uoms?.data?.total ?? 0,
        skus: skus?.data?.total ?? 0,
      }
    : {
        brands: getDemoBrands().length,
        categories: getDemoCategories().length,
        uoms: getDemoUoms().length,
        skus: getDemoSkus().length,
      };

  const session = await getSessionUser();
  const canWrite = hasPermission(session, 'catalog.write');

  return (
    <div>
      {!live && <DemoBadge />}
      <PageHeader
        eyebrow="Master data"
        title="Catalog"
        subtitle="The products, brands, categories and units everything else is built on. Create a unit and a category before the first product."
      />

      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <MasterCard href="/app/catalog/brands" title="Brands" count={counts.brands} note="Who makes the product." />
        <MasterCard href="/app/catalog/categories" title="Categories" count={counts.categories} note="How products are grouped." />
        <MasterCard href="/app/catalog/uoms" title="Units of measure" count={counts.uoms} note="Pieces, kilograms — how a product is counted." />
        <MasterCard href="/app/catalog/skus" title="Products" count={counts.skus} note="One row per sellable or makeable product." />
        <MasterCard href="/app/catalog/prices" title="Prices" count={counts.skus} note="Price lists, MRP and selling price the till charges." />
      </div>

      {live ? (
        <div className="mt-6">
          <CatalogExtras
            canWrite={canWrite}
            skus={skus?.data?.items ?? []}
            initialHsn={hsn?.data?.items ?? []}
            initialHsnTotal={hsn?.data?.total ?? 0}
            initialSlabs={slabs?.data?.items ?? []}
            initialSlabsTotal={slabs?.data?.total ?? 0}
          />
        </div>
      ) : (
        <p className="mt-6 text-sm text-muted">
          Tax slabs, HSN masters, barcodes and variants load from the live
          Catalog service — they are not shown from demo data.
        </p>
      )}
    </div>
  );
}
