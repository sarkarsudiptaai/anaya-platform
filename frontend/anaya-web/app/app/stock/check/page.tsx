// Check stock — day step 5 (route /app/stock/check). Wording follows
// anaya-user-journey-clean/day/check-stock.html: "See what you have,
// what is low, and what is free to sell."
//
// Fully server-rendered: the balances table reads Inventory through the
// Gateway, and each row links to ?sku=<id> for that SKU's ATP breakdown
// and ledger. When the gateway is unreachable the page shows the demo
// figures with a visible badge.
import { Suspense } from 'react';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import CheckStockTable, {
  type CheckStockRow,
  type SelectedSkuView,
} from '@/components/stock/CheckStockTable';
import {
  demoSkuName,
  getDemoBalances,
  getDemoLedger,
  DEMO_SKU_NAMES,
} from '@/components/stock/demo-stock';
import { getAtp, getLedger } from '@/lib/inventory-api';
import { getAllStockBalances } from '@/lib/inventory-api';
import { getSkuById } from '@/lib/procurement-api';
import { getStoreDirectory } from '@/lib/store-directory';
import { DEMO } from '@/lib/demo-data';

function DemoBadge() {
  return (
    <div
      role="status"
      className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300"
    >
      Demo data — backend unreachable
    </div>
  );
}

/** The established sayings from the journey's check-stock page (demo only). */
function demoSay(skuId: string): CheckStockRow['say'] {
  const name = DEMO_SKU_NAMES[skuId]?.name;
  if (name === 'Colgate') return { label: 'Fine for today', tone: 'green' };
  if (name === 'Toor Dal') return { label: 'Low — order more', tone: 'amber' };
  if (name === 'Amul Milk') return { label: 'Plenty', tone: 'green' };
  return undefined;
}

export default function CheckStockPage({
  searchParams,
}: {
  searchParams?: Promise<{ sku?: string }>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading stock…</p>}>
      <CheckStockContent searchParams={searchParams} />
    </Suspense>
  );
}

async function CheckStockContent({
  searchParams,
}: {
  searchParams?: Promise<{ sku?: string }>;
}) {
  await io();
  const params = (await searchParams) ?? {};
  const directory = getStoreDirectory();
  const stores = await directory.getStores();
  const defaultStore = stores[0];
  const storeName = defaultStore?.name ?? DEMO.store.name;
  const storeId = defaultStore?.id ?? '';

  const balancesResult = await getAllStockBalances(storeId);
  const mode = balancesResult.live ? 'live' : 'demo';

  let rows: CheckStockRow[] = [];
  let selected: SelectedSkuView | null = null;

  if (mode === 'live') {
    const balances = balancesResult.data ?? [];
    rows = await Promise.all(
      balances.map(async (balance) => {
        const skuResult = await getSkuById(balance.skuId);
        const skuName = skuResult.live ? (skuResult.data?.name ?? 'Unknown goods') : 'Unknown goods';
        const skuCode = skuResult.live ? (skuResult.data?.skuCode ?? balance.skuId) : balance.skuId;
        // No reorder level exists in this version, so a row is flagged
        // only when nothing is free to sell.
        const say =
          balance.availableQty === 0
            ? { label: 'Nothing free to sell', tone: 'red' as const }
            : undefined;
        return { balance, skuName, skuCode, say };
      }),
    );
    if (params.sku) {
      const row = rows.find((r) => r.balance.skuId === params.sku);
      if (row) {
        const [atpResult, ledgerResult] = await Promise.all([
          getAtp(params.sku, storeId),
          getLedger(params.sku, storeId, 1, 20),
        ]);
        if (atpResult.live && atpResult.data !== null) {
          selected = {
            skuId: params.sku,
            skuName: row.skuName,
            atp: atpResult.data,
            ledger: ledgerResult.live ? (ledgerResult.data?.items ?? []) : [],
          };
        }
      }
    }
  } else {
    const balances = getDemoBalances(storeId);
    rows = balances.map((balance) => ({
      balance,
      skuName: demoSkuName(balance.skuId) ?? 'Unknown goods',
      skuCode: balance.skuId,
      say: demoSay(balance.skuId),
    }));
    if (params.sku) {
      const row = rows.find((r) => r.balance.skuId === params.sku);
      if (row) {
        selected = {
          skuId: params.sku,
          skuName: row.skuName,
          atp: {
            skuId: row.balance.skuId,
            storeId,
            physicalQty: row.balance.physicalQty,
            reservedQty: row.balance.reservedQty,
            allocatedQty: row.balance.allocatedQty,
            quarantinedQty: row.balance.quarantinedQty,
            availableQty: row.balance.availableQty,
          },
          ledger: getDemoLedger(storeId, params.sku),
        };
      }
    }
  }

  return (
    <div>
      {mode === 'demo' && <DemoBadge />}
      <PageHeader
        eyebrow={`Today · ${storeName}`}
        title="Check stock"
        subtitle="See what you have, what is low, and what is free to sell."
      />
      <CheckStockTable
        storeName={storeName}
        rows={rows}
        selected={selected}
        showNoReorderNote={mode === 'live'}
      />
    </div>
  );
}
