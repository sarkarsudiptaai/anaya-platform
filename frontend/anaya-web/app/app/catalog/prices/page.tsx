// Prices (route /app/catalog/prices) — price lists + set price per
// product, Pricing service via Gateway. Live-first: when the backend is
// unreachable this says so plainly instead of showing demo prices.
import { Suspense } from 'react';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import PriceManager from '@/components/pricing/PriceManager';
import { getSkus, todayPeriod } from '@/lib/api';
import { getSessionUser } from '@/lib/auth';
import { listPriceListItems, listPriceLists } from '@/lib/pricing-api';
import { getStoreDirectory } from '@/lib/store-directory';

export default function PricesPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading prices…</p>}>
      <PricesContent />
    </Suspense>
  );
}

async function PricesContent() {
  await io();
  const [lists, skus, session, stores] = await Promise.all([
    listPriceLists(),
    getSkus(undefined, 1, 100),
    getSessionUser(),
    getStoreDirectory().getStores(),
  ]);
  const priceLists = lists.data ?? [];
  const firstList = priceLists.find((l) => l.status === 'ACTIVE') ?? priceLists[0];
  const items = firstList
    ? (await listPriceListItems(firstList.id)).data ?? []
    : [];
  const canWrite = session?.permissions.includes('pricing.write') ?? false;

  return (
    <div>
      <PageHeader
        eyebrow="Master data"
        title="Prices"
        subtitle="Price lists and the selling price the till charges. Create a list, activate it, set each product's MRP and selling price."
      />
      {!lists.live ? (
        <p role="alert" className="rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm font-semibold text-amber-300">
          Pricing service unreachable — prices cannot be shown or set right
          now. Check the backend is up, then refresh. No demo prices are
          shown here.
        </p>
      ) : (
        <PriceManager
          canWrite={canWrite}
          priceLists={priceLists}
          items={items}
          skus={skus.data?.items ?? []}
          stores={stores.map((s) => ({ id: s.id, name: s.name }))}
          today={todayPeriod()}
        />
      )}
    </div>
  );
}
