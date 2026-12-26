// Receive stock — day step 4 (route /app/stock/receive). Wording follows
// anaya-user-journey-clean/day/receive-stock.html: "The supplier's van
// is here. Count everything before you sign."
//
// The page loads open orders (SENT + PARTIALLY_RECEIVED) server-side.
// Demo figures ONLY on explicit opt-in (ANAYA_DEMO=1) when unreachable,
// like Sell; 401 → login, 403/5xx honest, unreachable w/o opt-in offline.
import { Suspense } from 'react';
import { redirect } from 'next/navigation';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import ReceiveFlow, {
  type OpenPoRow,
  type ReceiveLineView,
  type ReceivePoView,
} from '@/components/stock/ReceiveFlow';
import {
  demoSkuName,
  getDemoOpenPOs,
  getDemoPO,
  DEMO_SUPPLIERS,
} from '@/components/stock/demo-stock';
import { getBatches } from '@/lib/inventory-api';
import {
  getOpenPurchaseOrders,
  getReceivedPurchaseOrders,
  RECEIVABLE_PO_STATUSES,
  getPendingGoodsReceipts,
  getPurchaseOrder,
  getSkuById,
  getSuppliers,
} from '@/lib/procurement-api';
import type { PendingGrnView } from '@/components/stock/ReceiveFlow';
import { getStoreDirectory } from '@/lib/store-directory';
import PurchaseSetup from '@/components/stock/PurchaseSetup';
import { getDraftPurchaseOrders } from '@/lib/procurement-api';
import { getSkus } from '@/lib/api';
import { getSessionUser } from '@/lib/auth';
import { todayPeriod } from '@/lib/api';
import { DEMO } from '@/lib/demo-data';
import { config } from '@/lib/config';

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

/** Suggested receipt number: GRN-YYYYMMDD-HHMMSS, editable in the form. */
function newGrnNumber(now: Date = new Date()): string {
  const pad = (n: number) => String(n).padStart(2, '0');
  const stamp =
    `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}` +
    `-${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;
  return `GRN-${stamp}`;
}

export default function ReceivePage({
  searchParams,
}: {
  searchParams?: Promise<{ po?: string }>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading open orders…</p>}>
      <ReceiveContent searchParams={searchParams} />
    </Suspense>
  );
}

async function ReceiveContent({
  searchParams,
}: {
  searchParams?: Promise<{ po?: string }>;
}) {
  await io();
  const params = (await searchParams) ?? {};
  const directory = getStoreDirectory();
  const stores = await directory.getStores();
  const defaultStore = stores[0];
  const storeName = defaultStore?.name ?? DEMO.store.name;
  const storeId = defaultStore?.id ?? '';

  const openResult = await getOpenPurchaseOrders();
  if (openResult.kind === 'unauthenticated') redirect('/login');
  if (!openResult.live && openResult.kind !== 'unreachable') {
    return (<div><PageHeader eyebrow={`Today · ${storeName}`} title="Receive stock"
      subtitle="The supplier's van is here. Count everything before you sign." />
      <div role="alert" className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
        {openResult.kind === 'forbidden'
          ? 'You do not have permission to receive stock (procurement.read). Ask an administrator.'
          : `The procurement service answered ${openResult.status}. No demo figures are shown. Try again, or ask for help if it stays.`}
      </div></div>);
  }
  if (!openResult.live && !config.demoOptIn) {
    return (<div><PageHeader eyebrow={`Today · ${storeName}`} title="Receive stock"
      subtitle="The supplier's van is here. Count everything before you sign." />
      <div role="alert" className="rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200">
        The server is unreachable. This is not demo data and no orders are
        shown. Reconnect to receive stock.
      </div></div>);
  }
  const mode = openResult.live ? 'live' : 'demo';
  const session = await getSessionUser();
  const canWrite = session?.permissions.includes('procurement.write') ?? false;
  const [setupSuppliers, setupDrafts, setupSkus] = mode === 'live'
    ? await Promise.all([getSuppliers(), getDraftPurchaseOrders(), getSkus(undefined, 1, 100)])
    : [null, null, null];

  let pendingGrns: PendingGrnView[] = [];
  let closablePOs: OpenPoRow[] = [];
  let openPOs: OpenPoRow[] = [];
  let selected: ReceivePoView | null = null;
  let selectedNote: string | null = null;

  if (mode === 'live') {
    const suppliersResult = await getSuppliers();
    const supplierNames = new Map(
      (suppliersResult.live ? (suppliersResult.data ?? []) : []).map((s) => [s.id, s.name]),
    );
    const storeNames = new Map(stores.map((s) => [s.id, s.name]));
    openPOs = (openResult.data ?? []).map((po) => ({
      po,
      supplierName: supplierNames.get(po.supplierId) ?? 'Supplier',
      storeName: storeNames.get(po.storeId) ?? 'Store',
      ordered: po.lines.reduce((sum, l) => sum + l.qtyOrdered, 0),
      received: po.lines.reduce((sum, l) => sum + l.qtyReceived, 0),
    }));
    const receivedResult = await getReceivedPurchaseOrders();
    if (receivedResult.live && receivedResult.data !== null) {
      closablePOs = receivedResult.data.map((po) => ({
        po,
        supplierName: supplierNames.get(po.supplierId) ?? 'Supplier',
        storeName: storeNames.get(po.storeId) ?? 'Store',
        ordered: po.lines.reduce((sum, l) => sum + l.qtyOrdered, 0),
        received: po.lines.reduce((sum, l) => sum + l.qtyReceived, 0),
      }));
    }
    const pendingResult = await getPendingGoodsReceipts();
    if (pendingResult.live && pendingResult.data !== null) {
      pendingGrns = await Promise.all(pendingResult.data.map(async (grn) => {
        const poResult = await getPurchaseOrder(grn.poId);
        const lineNames: Record<string, string> = {};
        await Promise.all(grn.lines.map(async (line) => {
          const sku = await getSkuById(line.skuId);
          lineNames[line.id] = sku.live ? (sku.data?.name ?? 'Goods') : 'Goods';
        }));
        return { grn, poNumber: poResult.live ? (poResult.data?.poNumber ?? '') : '', lineNames };
      }));
    }
    if (params.po) {
      const poResult = await getPurchaseOrder(params.po);
      if (poResult.live && poResult.data !== null) {
        const po = poResult.data;
        if (!(RECEIVABLE_PO_STATUSES as readonly string[]).includes(po.status)) {
          selectedNote = `Order ${po.poNumber} is ${po.status} — it can no longer be received.`;
        } else {
          const lines: ReceiveLineView[] = await Promise.all(
            po.lines.map(async (poLine) => {
              const skuResult = await getSkuById(poLine.skuId);
              const batchesResult = await getBatches(poLine.skuId);
              return {
                poLine,
                skuName: skuResult.live ? (skuResult.data?.name ?? 'Unknown goods') : 'Unknown goods',
                skuCode: skuResult.live ? (skuResult.data?.skuCode ?? poLine.skuId) : poLine.skuId,
                batches: batchesResult.live ? (batchesResult.data ?? []) : [],
              };
            }),
          );
          selected = {
            po,
            supplierName: supplierNames.get(po.supplierId) ?? 'Supplier',
            storeName: storeNames.get(po.storeId) ?? 'Store',
            lines,
          };
        }
      } else {
        selectedNote = 'That order could not be opened — it may have been changed elsewhere.';
      }
    }
  } else {
    const demoPOs = getDemoOpenPOs(storeId);
    openPOs = demoPOs.map((po) => ({
      po,
      supplierName: DEMO_SUPPLIERS[0]?.name ?? 'Anaya Wholesale',
      storeName,
      ordered: po.lines.reduce((sum, l) => sum + l.qtyOrdered, 0),
      received: po.lines.reduce((sum, l) => sum + l.qtyReceived, 0),
    }));
    if (params.po) {
      const po = getDemoPO(storeId, params.po);
      if (po !== null) {
        selected = {
          po,
          supplierName: DEMO_SUPPLIERS[0]?.name ?? 'Anaya Wholesale',
          storeName,
          lines: po.lines.map((poLine) => ({
            poLine,
            skuName: demoSkuName(poLine.skuId) ?? 'Unknown goods',
            skuCode: poLine.skuId,
            batches: [],
          })),
        };
      } else {
        selectedNote = 'That order could not be opened in demo.';
      }
    }
  }

  return (
    <div>
      {mode === 'demo' && <DemoBadge />}
      <PageHeader
        eyebrow={`Today · ${storeName}`}
        title="Receive stock"
        subtitle="The supplier's van is here. Count everything before you sign."
      />
      {selectedNote !== null ? (
        <p className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm text-amber-200">
          {selectedNote}
        </p>
      ) : null}
      {mode === 'live' ? (
        <div className="mb-4">
          <PurchaseSetup
            canWrite={canWrite}
            suppliers={setupSuppliers?.data ?? []}
            draftPOs={setupDrafts?.data ?? []}
            skus={setupSkus?.data?.items ?? []}
            stores={stores.map((s) => ({ id: s.id, name: s.name }))}
            defaultPoNumber={`PO-${newGrnNumber().slice(4)}`}
            orderDate={todayPeriod()}
          />
        </div>
      ) : null}
      <ReceiveFlow
        key={selected?.po.id ?? 'none'}
        mode={mode}
        openPOs={openPOs}
        selected={selected}
        defaultGrnNumber={newGrnNumber()}
        receivedDate={todayPeriod()}
        pendingGrns={pendingGrns}
        closablePOs={closablePOs}
        canWrite={canWrite}
      />
    </div>
  );
}
