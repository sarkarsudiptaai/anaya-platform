// Catalog hub (route /app/catalog) — one card per master with its count,
// plus the read-only reference lists: tax slabs and HSN masters. Those two
// are reference data: no create/edit/delete on this screen, said plainly.
// Prices do NOT live here — a SKU has no price; prices live in Pricing.
import { Suspense } from 'react';
import Link from 'next/link';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import StatusPill from '@/components/ui/StatusPill';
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
  getDemoHsnMasters,
  getDemoSkus,
  getDemoTaxSlabs,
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
        getSkus(undefined, 1, 1),
        listTaxSlabs(1, 100),
        listHsnMasters(1, 100),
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

  const taxSlabs = live ? (slabs?.data?.items ?? []) : getDemoTaxSlabs();
  const hsnMasters = live ? (hsn?.data?.items ?? []) : getDemoHsnMasters();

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

      <h2 className="mt-6 text-lg font-bold text-ink-strong">Tax slabs</h2>
      <p className="m-0 text-sm text-muted">
        Reference data — shown here, not edited here. Rates come from the
        Catalog service; a rate that says “Not set” is master data still to
        confirm.
      </p>
      {taxSlabs.length === 0 ? (
        <p className="text-sm text-muted">No tax slabs yet.</p>
      ) : (
        <div className="mt-2 overflow-x-auto rounded-lg border border-panel-border bg-panel">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-panel-border text-left text-muted">
                <th className="px-4 py-2 font-semibold">Code</th>
                <th className="px-4 py-2 font-semibold">CGST %</th>
                <th className="px-4 py-2 font-semibold">SGST %</th>
                <th className="px-4 py-2 font-semibold">IGST %</th>
                <th className="px-4 py-2 font-semibold">From</th>
                <th className="px-4 py-2 font-semibold">To</th>
              </tr>
            </thead>
            <tbody>
              {taxSlabs.map((slab) => (
                <tr key={slab.id} className="border-b border-panel-border last:border-0">
                  <td className="px-4 py-2 font-semibold text-ink-strong">{slab.code}</td>
                  <td className="px-4 py-2 text-muted">{slab.cgstRate === null ? 'Not set' : String(slab.cgstRate)}</td>
                  <td className="px-4 py-2 text-muted">{slab.sgstRate === null ? 'Not set' : String(slab.sgstRate)}</td>
                  <td className="px-4 py-2 text-muted">{slab.igstRate === null ? 'Not set' : String(slab.igstRate)}</td>
                  <td className="px-4 py-2 text-muted">{slab.effectiveFrom ?? '—'}</td>
                  <td className="px-4 py-2 text-muted">{slab.effectiveTo ?? '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <h2 className="mt-6 text-lg font-bold text-ink-strong">HSN masters</h2>
      <p className="m-0 text-sm text-muted">
        Reference data — shown here, not edited here. A product’s GST rate
        comes from its HSN code through this list.
      </p>
      {hsnMasters.length === 0 ? (
        <p className="text-sm text-muted">No HSN masters yet.</p>
      ) : (
        <div className="mt-2 overflow-x-auto rounded-lg border border-panel-border bg-panel">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-panel-border text-left text-muted">
                <th className="px-4 py-2 font-semibold">HSN code</th>
                <th className="px-4 py-2 font-semibold">Description</th>
                <th className="px-4 py-2 font-semibold">GST %</th>
              </tr>
            </thead>
            <tbody>
              {hsnMasters.map((row) => (
                <tr key={row.id} className="border-b border-panel-border last:border-0">
                  <td className="px-4 py-2 font-semibold text-ink-strong">{row.hsnCode}</td>
                  <td className="px-4 py-2 text-muted">{row.description ?? '—'}</td>
                  <td className="px-4 py-2 text-muted">
                    {row.gstRate === null ? (
                      <StatusPill tone="amber">Not set</StatusPill>
                    ) : (
                      String(row.gstRate)
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
