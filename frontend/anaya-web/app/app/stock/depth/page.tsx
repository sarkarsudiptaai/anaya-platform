// Stock depth — Slice 8 (route /app/stock/depth): batch balances with
// expiry/FEFO order, in-transit bucket, weighted-average valuation.
// Live-first through the Gateway; honest empty/error state, no demo figures.
import { Suspense } from 'react';
import OperationsPanel from '@/components/operations/OperationsPanel';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import { getSessionUser } from '@/lib/auth';
import { getBatchBalances, getInTransit, getValuation } from '@/lib/inventory-api';
import { getStoreDirectory } from '@/lib/store-directory';

export default function StockDepthPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading stock depth…</p>}>
      <StockDepthContent />
    </Suspense>
  );
}

async function StockDepthContent() {
  await io();
  const session = await getSessionUser();
  const stores = await getStoreDirectory().getStores();
  const storeId = stores[0]?.id;
  const [batches, transit, valuation] = await Promise.all([
    getBatchBalances(storeId),
    getInTransit(storeId),
    getValuation(storeId),
  ]);
  const live = batches.live || transit.live;
  return (
    <div>
      <PageHeader
        title="Stock depth"
        subtitle="Batch balances (FEFO order), in-transit stock and weighted-average valuation."
      />
      {!live && (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          Backend unreachable — no figures shown rather than demo numbers.
        </div>
      )}
      <section className="mb-6">
        <h2 className="mb-2 text-base font-semibold">In transit (not sellable until receipt confirmed)</h2>
        {transit.data && transit.data.length > 0 ? (
          <table className="w-full text-left text-sm">
            <thead><tr><th>SKU</th><th>In transit</th><th>Physical</th><th>Available</th></tr></thead>
            <tbody>
              {transit.data.map((r) => (
                <tr key={`${r.skuId}-${r.storeId}`}>
                  <td className="font-mono text-xs">{r.skuId}</td>
                  <td>{r.inTransitQty}</td><td>{r.physicalQty}</td><td>{r.availableQty}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : <p className="text-sm text-slate-400">Nothing in transit.</p>}
      </section>
      <section className="mb-6">
        <h2 className="mb-2 text-base font-semibold">Batch balances (earliest expiry first)</h2>
        {batches.data && batches.data.length > 0 ? (
          <table className="w-full text-left text-sm">
            <thead><tr><th>Batch</th><th>Expiry</th><th>Status</th><th>Qty</th><th>Quarantined</th><th>Available</th></tr></thead>
            <tbody>
              {batches.data.map((b) => (
                <tr key={b.id}>
                  <td>{b.batchCode ?? b.batchId}</td><td>{b.expiryDate ?? '—'}</td>
                  <td>{b.batchStatus ?? '—'}</td><td>{b.qty}</td>
                  <td>{b.quarantinedQty}</td><td>{b.availableQty}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : <p className="text-sm text-slate-400">No batch balances yet.</p>}
      </section>
      <section>
        <h2 className="mb-2 text-base font-semibold">Valuation (weighted average)</h2>
        {valuation.data ? (
          <p className="text-sm">
            {valuation.data.skuStoreCount} SKU/store rows · qty {valuation.data.totalQty} ·
            total value ₹{valuation.data.totalValue.toLocaleString('en-IN')}
          </p>
        ) : <p className="text-sm text-slate-400">Valuation unavailable (needs inventory.valuation.read).</p>}
      </section>
      <OperationsPanel area="inventory" permissions={session?.permissions ?? []} />
    </div>
  );
}
