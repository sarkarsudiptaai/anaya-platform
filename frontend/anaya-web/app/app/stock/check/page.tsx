// Check stock — day step 5 (route /app/stock/check). Wording follows
// anaya-user-journey-clean/day/check-stock.html: "See what you have,
// what is low, and what is free to sell."
//
// Balances read Inventory through the Gateway; each row links to
// ?sku=<id> for ATP + ledger. Demo ONLY on explicit opt-in when
// unreachable, like Sell; 401 → login, 403/5xx honest. Live page also
// hosts minimal inventory ops (adjustments, quarantine release).
import { Suspense } from 'react';
import { redirect } from 'next/navigation';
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
import { config } from '@/lib/config';
import { getAdjustmentReasonCodes, getAdjustments } from '@/lib/inventory-api';
import { getSkus } from '@/lib/api';
import { getSessionUser } from '@/lib/auth';
import StockOps from '@/components/stock/StockOps';

function DemoBadge() {
  return (
    <div
      role="status"
      className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300"
    >
      DEMO DATA — explicit demo mode (ANAYA_DEMO=1), not your shop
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
  // q = global-search entity route (barcode/name/code filter).
  searchParams?: Promise<{ sku?: string; q?: string }>;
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
  searchParams?: Promise<{ sku?: string; q?: string }>;
}) {
  await io();
  const params = (await searchParams) ?? {};
  const directory = getStoreDirectory();
  const stores = await directory.getStores();
  const defaultStore = stores[0];
  const storeName = defaultStore?.name ?? DEMO.store.name;
  const storeId = defaultStore?.id ?? '';

  const balancesResult = await getAllStockBalances(storeId);
  if (balancesResult.kind === 'unauthenticated') redirect('/login');
  if (!balancesResult.live && balancesResult.kind !== 'unreachable') {
    return (<div><PageHeader eyebrow={`Today · ${storeName}`} title="Check stock"
      subtitle="See what you have, what is low, and what is free to sell." />
      <div role="alert" className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
        {balancesResult.kind === 'forbidden'
          ? 'You do not have permission to check stock (inventory.read). Ask an administrator.'
          : `The inventory service answered ${balancesResult.status}. No demo figures are shown. Try again, or ask for help if it stays.`}
      </div></div>);
  }
  if (!balancesResult.live && !config.demoOptIn) {
    return (<div><PageHeader eyebrow={`Today · ${storeName}`} title="Check stock"
      subtitle="See what you have, what is low, and what is free to sell." />
      <div role="alert" className="rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200">
        The server is unreachable. This is not demo data and no stock
        figures are shown. Reconnect to check stock.
      </div></div>);
  }
  const mode = balancesResult.live ? 'live' : 'demo';

  let rows: CheckStockRow[] = [];
  let selected: SelectedSkuView | null = null;
  const barcodes = new Map<string, string>();

  if (mode === 'live') {
    const balances = balancesResult.data ?? [];
    rows = await Promise.all(
      balances.map(async (balance) => {
        const skuResult = await getSkuById(balance.skuId);
        const skuName = skuResult.live ? (skuResult.data?.name ?? 'Unknown goods') : 'Unknown goods';
        const skuCode = skuResult.live ? (skuResult.data?.skuCode ?? balance.skuId) : balance.skuId;
        if (skuResult.live && skuResult.data?.barcode) {
          barcodes.set(balance.skuId, skuResult.data.barcode);
        }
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

  // ?q= from global search: filter the displayed rows by name, code or
  // barcode. Stock ops below keep the full row set.
  const q = (params.q ?? '').trim().toLowerCase();
  const displayRows = q
    ? rows.filter(
        (r) =>
          r.skuName.toLowerCase().includes(q) ||
          r.skuCode.toLowerCase().includes(q) ||
          (barcodes.get(r.balance.skuId) ?? '').toLowerCase().includes(q),
      )
    : rows;

  const session = mode === 'live' ? await getSessionUser() : null;
  const canWriteInventory = session?.permissions.includes('inventory.write') ?? false;
  const [adjustmentsResult, skusResult, reasonCodesResult] = mode === 'live'
    ? await Promise.all([getAdjustments(storeId), getSkus(undefined, 1, 100), getAdjustmentReasonCodes()])
    : [null, null, null];
  const skuNames: Record<string, string> = {};
  for (const r of rows) skuNames[r.balance.skuId] = r.skuName;
  for (const sku of skusResult?.data?.items ?? []) skuNames[sku.id] = sku.name;

  return (
    <div>
      {mode === 'demo' && <DemoBadge />}
      <PageHeader
        eyebrow={`Today · ${storeName}`}
        title="Check stock"
        subtitle="See what you have, what is low, and what is free to sell."
      />
      {q ? (
        <p role="status" className="mb-4 text-sm text-muted">
          Showing stock matching “{params.q}” ({displayRows.length} of{' '}
          {rows.length}).{' '}
          <a href="/app/stock/check" className="font-medium text-teal-300 underline">
            Clear filter
          </a>
          {displayRows.length === 0
            ? ' No goods at this store match that barcode, code or name.'
            : ''}
        </p>
      ) : null}
      <CheckStockTable
        storeName={storeName}
        rows={displayRows}
        selected={selected}
        showNoReorderNote={mode === 'live'}
      />
      {mode === 'live' ? (
        <div className="mt-4">
          <StockOps
            canWrite={canWriteInventory}
            storeId={storeId}
            storeName={storeName}
            skus={(skusResult?.data?.items ?? []).map((x) => ({ id: x.id, name: x.name, skuCode: x.skuCode }))}
            skuNames={skuNames}
            adjustments={adjustmentsResult?.data ?? []}
            reasonCodes={reasonCodesResult?.data ?? []}
            adjustmentsError={adjustmentsResult && !adjustmentsResult.live
              ? `Adjustments could not be loaded (service answered ${adjustmentsResult.status}).` : null}
            quarantined={rows.filter((r) => r.balance.quarantinedQty > 0).map((r) => ({
              skuId: r.balance.skuId, skuName: r.skuName, quarantinedQty: r.balance.quarantinedQty,
            }))}
          />
        </div>
      ) : null}
    </div>
  );
}
