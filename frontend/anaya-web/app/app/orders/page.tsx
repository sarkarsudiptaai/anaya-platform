// Orders & delivery — Slice 9 (route /app/orders, S-E11.8): order cycle,
// deliveries with POD state, COD collections, courier settlement, pickups.
// Live-first through the Gateway; honest unreachable state, no demo figures.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import {
  codOutstanding, getCodCollections, getDeliveries, getOrders,
  getPickups, getSettlements,
} from '@/lib/orders-api';

export default function OrdersPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading orders…</p>}>
      <OrdersContent />
    </Suspense>
  );
}

async function OrdersContent() {
  await io();
  const [orders, deliveries, cod, settlements, pickups] = await Promise.all([
    getOrders(1, 20), getDeliveries(1, 20), getCodCollections(),
    getSettlements(), getPickups(),
  ]);
  const live = orders.live || deliveries.live;
  const outstanding = cod.data ? codOutstanding(cod.data.items) : null;
  return (
    <div>
      <PageHeader
        title="Orders & delivery"
        subtitle="Billing, dispatch, proof of delivery, COD and courier settlement."
      />
      {!live && (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          Backend unreachable — no figures shown rather than demo numbers.
        </div>
      )}
      {outstanding !== null && (
        <p className="mb-4 text-sm">
          COD outstanding: <strong>₹{outstanding.toLocaleString('en-IN')}</strong>
          {' '}({cod.data?.total ?? 0} collection records)
        </p>
      )}
      <section className="mb-6 overflow-x-auto">
        <h2 className="mb-2 text-base font-semibold">Orders</h2>
        {orders.data && orders.data.items.length > 0 ? (
          <table className="w-full text-left text-sm">
            <thead><tr><th>Order</th><th>Status</th><th>Type</th><th>Payment</th><th>Total</th><th>Promise</th></tr></thead>
            <tbody>
              {orders.data.items.map((o) => (
                <tr key={o.id}>
                  <td>{o.orderNumber}</td><td>{o.status}</td>
                  <td>{o.fulfilmentType}</td><td>{o.paymentMode}</td>
                  <td>₹{o.totalAmount.toLocaleString('en-IN')}</td>
                  <td>{o.promiseDate ?? '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : <p className="text-sm text-slate-400">No orders yet.</p>}
      </section>
      <section className="mb-6 overflow-x-auto">
        <h2 className="mb-2 text-base font-semibold">Deliveries & proof of delivery</h2>
        {deliveries.data && deliveries.data.items.length > 0 ? (
          <table className="w-full text-left text-sm">
            <thead><tr><th>Courier / rider</th><th>Tracking</th><th>Status</th><th>Attempts</th><th>POD recipient</th><th>COD due</th></tr></thead>
            <tbody>
              {deliveries.data.items.map((d) => (
                <tr key={d.id}>
                  <td>{d.riderName ?? d.courier}</td>
                  <td>{d.trackingNumber ?? '—'}</td><td>{d.status}</td>
                  <td>{d.attemptCount}</td>
                  <td>{d.podRecipientName ?? '—'}</td>
                  <td>{d.codAmountDue > 0 ? `₹${d.codAmountDue.toLocaleString('en-IN')}` : '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : <p className="text-sm text-slate-400">No deliveries yet.</p>}
      </section>
      <section className="mb-6 overflow-x-auto">
        <h2 className="mb-2 text-base font-semibold">Courier settlement</h2>
        {settlements.data && settlements.data.items.length > 0 ? (
          <table className="w-full text-left text-sm">
            <thead><tr><th>Courier</th><th>Remittance</th><th>Expected</th><th>Remitted</th><th>Shortage</th><th>Status</th></tr></thead>
            <tbody>
              {settlements.data.items.map((s) => (
                <tr key={s.id}>
                  <td>{s.courier}</td><td>{s.remittanceReference}</td>
                  <td>₹{s.expectedAmount.toLocaleString('en-IN')}</td>
                  <td>₹{s.remittedAmount.toLocaleString('en-IN')}</td>
                  <td>₹{s.shortageAmount.toLocaleString('en-IN')}</td>
                  <td>{s.status}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : <p className="text-sm text-slate-400">No settlements yet.</p>}
      </section>
      <section className="overflow-x-auto">
        <h2 className="mb-2 text-base font-semibold">Returns pickups</h2>
        {pickups.data && pickups.data.items.length > 0 ? (
          <table className="w-full text-left text-sm">
            <thead><tr><th>Type</th><th>Status</th><th>Courier</th><th>Failure</th></tr></thead>
            <tbody>
              {pickups.data.items.map((p) => (
                <tr key={p.id}>
                  <td>{p.pickupType}</td><td>{p.status}</td>
                  <td>{p.courier ?? '—'}</td><td>{p.failureReason ?? '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : <p className="text-sm text-slate-400">No pickups scheduled.</p>}
      </section>
    </div>
  );
}
