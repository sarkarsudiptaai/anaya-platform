// Prices (route /app/catalog/prices) — price lists + set price per
// product, Pricing service via Gateway. Live-first: when the backend is
// unreachable this says so plainly instead of showing demo prices.
import { Suspense } from 'react';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import PriceManager from '@/components/pricing/PriceManager';
import PricingExtras from '@/components/pricing/PricingExtras';
import ListPager from '@/components/ui/ListPager';
import { parsePage } from '@/lib/list-utils';
import { getSkus, todayPeriod } from '@/lib/api';
import { getSessionUser } from '@/lib/auth';
import { listPriceListItemsPaged, listPriceLists } from '@/lib/pricing-api';
import { getStoreDirectory } from '@/lib/store-directory';

export default function PricesPage({
  searchParams,
}: {
  searchParams: Promise<{ listId?: string; page?: string }>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading prices…</p>}>
      <PricesContent searchParams={searchParams} />
    </Suspense>
  );
}

async function PricesContent({
  searchParams,
}: {
  searchParams: Promise<{ listId?: string; page?: string }>;
}) {
  await io();
  const sp = await searchParams;
  const itemPage = parsePage(sp.page);
  const [lists, skus, session, stores] = await Promise.all([
    listPriceLists(),
    getSkus(undefined, 1, 100),
    getSessionUser(),
    getStoreDirectory().getStores(),
  ]);
  const priceLists = lists.data ?? [];
  // Slice B: any list's items (selected via ?listId=), paginated —
  // not only the first/active list.
  const selectedList = priceLists.find((l) => l.id === sp.listId)
    ?? priceLists.find((l) => l.status === 'ACTIVE') ?? priceLists[0];
  const itemsResult = selectedList
    ? await listPriceListItemsPaged(selectedList.id, itemPage, 20)
    : null;
  const items = itemsResult?.data?.items ?? [];
  const itemsTotal = itemsResult?.data?.total ?? 0;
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
        <>
          <PriceManager
            canWrite={canWrite}
            priceLists={priceLists}
            items={items}
            itemsTotal={itemsTotal}
            selectedListId={selectedList?.id}
            skus={skus.data?.items ?? []}
            stores={stores.map((s) => ({ id: s.id, name: s.name }))}
            today={todayPeriod()}
          />
          {selectedList ? (
            <ListPager base="/app/catalog/prices"
              params={{ listId: selectedList.id }}
              page={itemPage} total={itemsTotal} pageSize={20}
              label={`Items in ${selectedList.name}`} />
          ) : null}
          <PricingExtras
            canWrite={canWrite}
            skus={skus.data?.items ?? []}
            priceLists={priceLists}
            stores={stores.map((s) => ({ id: s.id, name: s.name }))}
          />
        </>
      )}
    </div>
  );
}
