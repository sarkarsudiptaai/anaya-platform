// Orders & delivery workbench (Slice 9, S-E11.8): order detail + lifecycle,
// minimal create (channel/customer/store/lines), delivery execution with
// POD, COD collection, courier settlement approval, pickup confirmation.
// Every button is status- and permission-gated to mirror the backend;
// section errors are shown per section, never masked as "empty".
'use client';

import { useState, useTransition } from 'react';
import { useFormDraft } from '@/lib/draft';
import { useRouter } from 'next/navigation';

import {
  DELIVERY_STATUSES, ORDER_STATUSES, codRecordable, deliveryActionsFor,
  orderActionsFor, ordersCan, pickupConfirmable, sectionErrorMessage,
  settlementApprovable, type Channel, type CodCollection,
  type CourierSettlement, type DeliverySummary, type OrderAction,
  type OrderLine, type OrderSummary, type PickupRequest, type SectionError,
} from '@/lib/orders-shared';
import {
  addLineAction, approveSettlementAction, assignRiderAction,
  codCollectionAction, confirmPickupAction, createOrderAction,
  deliveredAction, failedAction, orderDetailAction, orderLifecycleAction,
  outForDeliveryAction, podOtpAction, removeLineAction, rtoAction,
  rtoReceivedAction, type OrdersActionResult,
} from './actions';

const inputClass =
  'rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn =
  'rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';
const sectionClass = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const heading = 'mb-3 text-base font-semibold text-ink-strong';
const inr = (n: number) => `₹${n.toLocaleString('en-IN', { maximumFractionDigits: 2 })}`;
const today = () => new Date().toISOString().slice(0, 10);

export type OrdersData = {
  orders: OrderSummary[]; ordersTotal: number; orderPage: number;
  orderQuery?: string; searchNote?: string | null;
  orderStatus: string; ordersError: SectionError;
  deliveries: DeliverySummary[]; deliveriesTotal: number;
  deliveryPage: number; deliveryStatus: string; deliveriesError: SectionError;
  cod: CodCollection[]; codError: SectionError; codOutstanding: number | null;
  settlements: CourierSettlement[]; settlementsError: SectionError;
  pickups: PickupRequest[]; pickupsError: SectionError;
  channels: Channel[]; channelsError: SectionError;
  customers: { id: string; label: string }[]; customersError: SectionError;
  stores: { id: string; label: string }[];
  skus: { id: string; label: string }[]; skusError: SectionError;
  permissions: string[];
};

const ACTION_LABELS: Record<OrderAction, string> = {
  confirm: 'Confirm', allocate: 'Allocate', picked: 'Mark picked',
  packed: 'Mark packed', dispatched: 'Mark dispatched',
  delivered: 'Mark delivered', close: 'Close', cancel: 'Cancel order',
};

function SectionErrorNote({ error, what, permission }: {
  error: SectionError; what: string; permission?: string;
}) {
  const message = sectionErrorMessage(error, what, permission);
  if (!message) return null;
  return (
    <p role="status" className="mb-3 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
      {message}
    </p>
  );
}

function Pager({ page, total, pageSize, onPage }: {
  page: number; total: number; pageSize: number; onPage: (p: number) => void;
}) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
  if (pages <= 1) return null;
  return (
    <div className="mt-3 flex items-center gap-2 text-sm">
      <button type="button" className={btn} disabled={page <= 1}
        onClick={() => onPage(page - 1)}>Previous</button>
      <span className="text-slate-400">Page {page} of {pages} ({total} records)</span>
      <button type="button" className={btn} disabled={page >= pages}
        onClick={() => onPage(page + 1)}>Next</button>
    </div>
  );
}

export default function OrdersClient({ data }: { data: OrdersData }) {
  const router = useRouter();
  const [pending, startTransition] = useTransition();
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const can = (p: string) => ordersCan(data.permissions, p);
  const canWrite = can('orders.write');
  const canDelivery = can('orders.delivery.write');
  const canSettlementWrite = can('orders.settlement.write');
  const canSettlementApprove = can('orders.settlement.approve');

  // Detail panel
  const [detail, setDetail] = useState<OrderSummary | null>(null);
  const [detailLines, setDetailLines] = useState<OrderLine[]>([]);
  const [detailLinesError, setDetailLinesError] = useState<string | undefined>();
  const [lineForm, setLineForm] = useState(
    { skuId: '', qty: '1', unitPrice: '', taxRate: '', hsn: '' });

  // Create form
  const [create, setCreate, clearCreateDraft] = useFormDraft('orders-create', {
    orderNumber: '', channelId: '', customerId: '', storeId: '',
    orderDate: today(), skuId: '', qty: '1', unitPrice: '',
  });
  const [idemKey, setIdemKey] = useState(() => crypto.randomUUID());

  // Delivery panel
  const [deliveryId, setDeliveryId] = useState<string | null>(null);
  const [rider, setRider] = useState({ name: '', phone: '' });
  const [pod, setPod] = useState(
    { recipientName: '', otp: '', signatureRef: '', photoRef: '' });
  const [failReason, setFailReason] = useState('');
  const [rtoReason, setRtoReason] = useState('');
  const [codForm, setCodForm] = useState({ amount: '', method: 'CASH', reference: '' });
  const [issuedOtp, setIssuedOtp] = useState<string | null>(null);

  const delivery = data.deliveries.find((d) => d.id === deliveryId) ?? null;
  const codForDelivery = delivery
    ? data.cod.find((c) => c.deliveryId === delivery.id) : undefined;
  const skuLabel = (skuId: string) =>
    data.skus.find((s) => s.id === skuId)?.label ?? `SKU ${skuId.slice(0, 8)}…`;
  const customerLabel = (id: string | null) => !id ? '—'
    : data.customers.find((c) => c.id === id)?.label ?? `Customer ${id.slice(0, 8)}…`;
  const storeLabel = (id: string | null) => !id ? '—'
    : data.stores.find((s) => s.id === id)?.label ?? `Store ${id.slice(0, 8)}…`;

  function navigate(patch: Record<string, string>) {
    const q = new URLSearchParams({
      q: data.orderQuery ?? '',
      orderStatus: data.orderStatus, orderPage: String(data.orderPage),
      deliveryStatus: data.deliveryStatus,
      deliveryPage: String(data.deliveryPage),
    });
    for (const [k, v] of Object.entries(patch)) {
      if (v) q.set(k, v); else q.delete(k);
    }
    router.push(`/app/orders?${q.toString()}`);
  }

  function run(work: () => Promise<OrdersActionResult>,
    after?: (r: OrdersActionResult) => void) {
    setError(null); setNote(null);
    startTransition(async () => {
      const result = await work();
      if (!result.ok) setError(result.error ?? 'Something went wrong.');
      else setNote(result.note ?? 'Done.');
      after?.(result);
      if (result.ok) router.refresh();
    });
  }

  function openDetail(id: string) {
    setError(null);
    startTransition(async () => {
      const result = await orderDetailAction(id);
      if (!result.ok || !result.order) {
        setError(result.error ?? 'Could not read the order.');
        return;
      }
      setDetail(result.order);
      setDetailLines(result.lines ?? []);
      setDetailLinesError(result.linesError);
    });
  }

  function refreshDetail(id: string) {
    startTransition(async () => {
      const result = await orderDetailAction(id);
      if (result.ok && result.order) {
        setDetail(result.order);
        setDetailLines(result.lines ?? []);
        setDetailLinesError(result.linesError);
      }
    });
  }

  return (
    <div>
      {error ? <p role="alert" className="mb-4 rounded-lg border border-red-500 bg-red-500/10 px-4 py-2 text-sm text-red-200">{error}</p> : null}
      {note ? <p role="status" className="mb-4 rounded-lg border border-teal-500 bg-teal-500/10 px-4 py-2 text-sm text-teal-200">{note}</p> : null}
      {data.codOutstanding !== null && !data.codError ? (
        <p className="mb-4 text-sm">
          COD outstanding: <strong>{inr(data.codOutstanding)}</strong>
          {' '}({data.cod.length} collection records loaded)
        </p>
      ) : null}

      {canWrite ? (
        <section className={sectionClass}>
          <h2 className={heading}>Create order (draft)</h2>
          <SectionErrorNote error={data.channelsError} what="channels" permission="orders.read" />
          <SectionErrorNote error={data.customersError} what="the customer picker (customer is optional)" permission="customer.read" />
          <SectionErrorNote error={data.skusError} what="the SKU picker (first line is optional)" permission="catalog.read" />
          {!data.channelsError && data.channels.length === 0 ? (
            <p role="status" className="mb-3 text-sm text-amber-300">
              No channels exist yet — an order needs a channel, so create one
              in the backend first (there is no channel master screen here).
            </p>
          ) : null}
          <div className="flex flex-wrap gap-2">
            <input aria-label="Order number" value={create.orderNumber}
              onChange={(e) => setCreate({ ...create, orderNumber: e.target.value })}
              placeholder="Order number" className={inputClass} />
            <select aria-label="Channel" value={create.channelId}
              onChange={(e) => setCreate({ ...create, channelId: e.target.value })}
              className={inputClass}>
              <option value="">Pick channel (required)</option>
              {data.channels.map((c) => (
                <option key={c.id} value={c.id}>{c.name} ({c.code})</option>
              ))}
            </select>
            <select aria-label="Customer" value={create.customerId}
              onChange={(e) => setCreate({ ...create, customerId: e.target.value })}
              className={inputClass}>
              <option value="">No customer</option>
              {data.customers.map((c) => (
                <option key={c.id} value={c.id}>{c.label}</option>
              ))}
            </select>
            <select aria-label="Store" value={create.storeId}
              onChange={(e) => setCreate({ ...create, storeId: e.target.value })}
              className={inputClass}>
              <option value="">No store</option>
              {data.stores.map((s) => (
                <option key={s.id} value={s.id}>{s.label}</option>
              ))}
            </select>
            <input aria-label="Order date" type="date" value={create.orderDate}
              onChange={(e) => setCreate({ ...create, orderDate: e.target.value })}
              className={inputClass} />
          </div>
          <div className="mt-2 flex flex-wrap items-center gap-2">
            <select aria-label="First line SKU" value={create.skuId}
              onChange={(e) => setCreate({ ...create, skuId: e.target.value })}
              className={inputClass}>
              <option value="">First line: none yet</option>
              {data.skus.map((s) => (
                <option key={s.id} value={s.id}>{s.label}</option>
              ))}
            </select>
            <input aria-label="First line quantity" type="number" min="0" step="any"
              value={create.qty}
              onChange={(e) => setCreate({ ...create, qty: e.target.value })}
              placeholder="Qty" className={`${inputClass} w-24`} />
            <input aria-label="First line unit price" type="number" min="0" step="any"
              value={create.unitPrice}
              onChange={(e) => setCreate({ ...create, unitPrice: e.target.value })}
              placeholder="Agreed unit price ₹" className={inputClass} />
            <button type="button" className={btn} disabled={pending}
              onClick={() => run(() => createOrderAction({
                orderNumber: create.orderNumber, channelId: create.channelId,
                customerId: create.customerId, storeId: create.storeId,
                orderDate: create.orderDate, idempotencyKey: idemKey,
                line: create.skuId ? {
                  skuId: create.skuId, qtyOrdered: Number(create.qty),
                  unitPrice: Number(create.unitPrice || 0),
                } : undefined,
              }), (r) => {
                if (r.ok) {
                  clearCreateDraft();
                  setIdemKey(crypto.randomUUID());
                  setCreate({ ...create, orderNumber: '', skuId: '', unitPrice: '' });
                }
                if (r.order) openDetail(r.order.id);
              })}>
              Create draft order
            </button>
          </div>
          <p className="mt-2 text-xs text-slate-400">
            Lines can be added only while the order is DRAFT; the total is
            derived from lines by the backend, never typed.
          </p>
        </section>
      ) : null}

      <section className={sectionClass}>
        <h2 className={heading}>Orders</h2>
        <SectionErrorNote error={data.ordersError} what="orders" permission="orders.read" />
        <div className="mb-3 flex flex-wrap items-center gap-2">
          <label className="text-sm text-slate-300" htmlFor="order-status">Status</label>
          <form className="flex items-center gap-2" onSubmit={(e) => {
            e.preventDefault();
            const v = new FormData(e.currentTarget).get('q');
            navigate({ q: typeof v === 'string' ? v.trim() : '', orderPage: '1' });
          }}>
            <input name="q" type="search" defaultValue={data.orderQuery ?? ''}
              aria-label="Search orders by number" placeholder="Order number…"
              className={inputClass} />
            <button type="submit" className={btn}>Search</button>
            {data.orderQuery ? (
              <button type="button" className={btn}
                onClick={() => navigate({ q: '', orderPage: '1' })}>Clear</button>
            ) : null}
          </form>
          <select id="order-status" value={data.orderStatus} className={inputClass}
            onChange={(e) => navigate({ orderStatus: e.target.value, orderPage: '1' })}>
            <option value="">All statuses</option>
            {ORDER_STATUSES.map((s) => <option key={s} value={s}>{s}</option>)}
          </select>
        </div>
        {data.searchNote ? <p role="status" className="mb-2 text-xs text-slate-400">{data.searchNote}</p> : null}
        {!data.ordersError && data.orders.length === 0 ? (
          <p className="text-sm text-slate-400">No orders{data.orderQuery ? ` matching “${data.orderQuery}”` : data.orderStatus ? ` with status ${data.orderStatus}` : ''} yet.</p>
        ) : data.orders.length > 0 ? (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead><tr><th>Order</th><th>Status</th><th>Customer</th><th>Type</th><th>Payment</th><th>Total</th><th>Promise</th><th /></tr></thead>
              <tbody>
                {data.orders.map((o) => (
                  <tr key={o.id} className="border-t border-slate-800">
                    <td className="py-2">{o.orderNumber}</td><td>{o.status}</td>
                    <td>{customerLabel(o.customerId)}</td>
                    <td>{o.fulfilmentType}</td><td>{o.paymentMode}</td>
                    <td>{inr(o.totalAmount)}</td>
                    <td>{o.promiseDate ?? '—'}</td>
                    <td><button type="button" className={btn} disabled={pending}
                      onClick={() => openDetail(o.id)}>View</button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : null}
        <Pager page={data.orderPage} total={data.ordersTotal} pageSize={20}
          onPage={(p) => navigate({ orderPage: String(p) })} />

        {detail ? (
          <div className="mt-4 rounded-lg border border-teal-500/40 p-4">
            <h3 className="font-semibold">
              {detail.orderNumber} · {detail.status} · {inr(detail.totalAmount)}
            </h3>
            <p className="mt-1 text-sm text-slate-300">
              Customer {customerLabel(detail.customerId)} · Store {storeLabel(detail.storeId)}
              {' · '}{detail.fulfilmentType} · {detail.paymentMode}
              {' · '}Ordered {detail.orderDate}
              {detail.promiseDate ? ` · Promise ${detail.promiseDate}` : ''}
              {detail.deliveryPincode ? ` · Pincode ${detail.deliveryPincode}` : ''}
              {detail.deliveryCharge > 0 ? ` · Delivery ${inr(detail.deliveryCharge)}` : ''}
              {detail.codFee > 0 ? ` · COD fee ${inr(detail.codFee)}` : ''}
            </p>
            {detailLinesError ? (
              <p role="status" className="mt-2 text-sm text-amber-300">{detailLinesError}</p>
            ) : detailLines.length === 0 ? (
              <p className="mt-2 text-sm text-slate-400">No lines on this order yet.</p>
            ) : (
              <div className="mt-2 overflow-x-auto">
                <table className="w-full text-left text-sm">
                  <thead><tr><th>SKU</th><th>Ordered</th><th>Allocated</th><th>Fulfilled</th><th>Delivered</th><th>Unit price</th><th>Line total</th><th /></tr></thead>
                  <tbody>
                    {detailLines.map((l) => (
                      <tr key={l.id} className="border-t border-slate-800">
                        <td className="py-1">{skuLabel(l.skuId)}
                          {l.hsnCode ? <span className="text-slate-500"> · HSN {l.hsnCode}</span> : null}
                        </td>
                        <td>{l.qtyOrdered}</td><td>{l.qtyAllocated}</td>
                        <td>{l.qtyFulfilled}</td><td>{l.qtyDelivered}</td>
                        <td>{inr(l.unitPrice)}</td><td>{inr(l.lineTotal)}</td>
                        <td>{canWrite && detail.status === 'DRAFT' ? (
                          <button type="button" className={btn} disabled={pending}
                            onClick={() => run(
                              () => removeLineAction(detail.id, l.id),
                              () => refreshDetail(detail.id))}>Remove</button>
                        ) : null}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
            {canWrite && detail.status === 'DRAFT' ? (
              <div className="mt-3 flex flex-wrap gap-2">
                <select aria-label="Line SKU" value={lineForm.skuId}
                  onChange={(e) => setLineForm({ ...lineForm, skuId: e.target.value })}
                  className={inputClass}>
                  <option value="">Pick SKU</option>
                  {data.skus.map((s) => (
                    <option key={s.id} value={s.id}>{s.label}</option>
                  ))}
                </select>
                <input aria-label="Line quantity" type="number" min="0" step="any"
                  value={lineForm.qty}
                  onChange={(e) => setLineForm({ ...lineForm, qty: e.target.value })}
                  placeholder="Qty" className={`${inputClass} w-24`} />
                <input aria-label="Line unit price" type="number" min="0" step="any"
                  value={lineForm.unitPrice}
                  onChange={(e) => setLineForm({ ...lineForm, unitPrice: e.target.value })}
                  placeholder="Agreed unit price ₹" className={inputClass} />
                <input aria-label="Line tax rate percent" type="number" min="0" step="any"
                  value={lineForm.taxRate}
                  onChange={(e) => setLineForm({ ...lineForm, taxRate: e.target.value })}
                  placeholder="Tax % (optional)" className={`${inputClass} w-36`} />
                <input aria-label="Line HSN" value={lineForm.hsn}
                  onChange={(e) => setLineForm({ ...lineForm, hsn: e.target.value })}
                  placeholder="HSN (optional)" className={`${inputClass} w-36`} />
                <button type="button" className={btn} disabled={pending}
                  onClick={() => run(() => addLineAction(detail.id, {
                    skuId: lineForm.skuId, qtyOrdered: Number(lineForm.qty),
                    unitPrice: Number(lineForm.unitPrice || 0),
                    taxRatePercent: lineForm.taxRate, hsnCode: lineForm.hsn,
                  }), () => refreshDetail(detail.id))}>Add line</button>
              </div>
            ) : null}
            {canWrite && orderActionsFor(detail.status).length > 0 ? (
              <div className="mt-3 flex flex-wrap gap-2">
                {orderActionsFor(detail.status).map((action) => (
                  <button key={action} type="button" className={btn} disabled={pending}
                    onClick={() => run(
                      () => orderLifecycleAction(detail.id, action),
                      () => refreshDetail(detail.id))}>
                    {ACTION_LABELS[action]}
                  </button>
                ))}
              </div>
            ) : null}
            {!canWrite ? (
              <p className="mt-2 text-xs text-slate-400">
                Lifecycle actions need orders.write.
              </p>
            ) : null}
          </div>
        ) : null}
      </section>

      <section className={sectionClass}>
        <h2 className={heading}>Deliveries & proof of delivery</h2>
        <SectionErrorNote error={data.deliveriesError} what="deliveries" permission="orders.read" />
        <SectionErrorNote error={data.codError} what="COD collections" permission="orders.read" />
        <div className="mb-3 flex flex-wrap items-center gap-2">
          <label className="text-sm text-slate-300" htmlFor="delivery-status">Status</label>
          <select id="delivery-status" value={data.deliveryStatus} className={inputClass}
            onChange={(e) => navigate({ deliveryStatus: e.target.value, deliveryPage: '1' })}>
            <option value="">All statuses</option>
            {DELIVERY_STATUSES.map((s) => <option key={s} value={s}>{s}</option>)}
          </select>
        </div>
        {!data.deliveriesError && data.deliveries.length === 0 ? (
          <p className="text-sm text-slate-400">No deliveries{data.deliveryStatus ? ` with status ${data.deliveryStatus}` : ''} yet.</p>
        ) : data.deliveries.length > 0 ? (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead><tr><th>Courier / rider</th><th>Tracking</th><th>Status</th><th>Attempts</th><th>POD recipient</th><th>COD due</th><th /></tr></thead>
              <tbody>
                {data.deliveries.map((d) => (
                  <tr key={d.id} className="border-t border-slate-800">
                    <td className="py-2">{d.riderName ?? d.courier}</td>
                    <td>{d.trackingNumber ?? '—'}</td><td>{d.status}</td>
                    <td>{d.attemptCount}</td>
                    <td>{d.podRecipientName ?? '—'}</td>
                    <td>{d.codAmountDue > 0 ? inr(d.codAmountDue) : '—'}</td>
                    <td><button type="button" className={btn}
                      onClick={() => { setDeliveryId(d.id); setIssuedOtp(null); }}>
                      Manage</button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : null}
        <Pager page={data.deliveryPage} total={data.deliveriesTotal} pageSize={20}
          onPage={(p) => navigate({ deliveryPage: String(p) })} />

        {delivery ? (
          <div className="mt-4 rounded-lg border border-teal-500/40 p-4">
            <h3 className="font-semibold">
              {delivery.courier} · {delivery.status}
              {delivery.trackingNumber ? ` · ${delivery.trackingNumber}` : ''}
              {delivery.riderName ? ` · Rider ${delivery.riderName}` : ''}
            </h3>
            {delivery.failureReason ? (
              <p className="mt-1 text-sm text-amber-300">{delivery.failureReason}</p>
            ) : null}
            {issuedOtp ? (
              <p role="status" className="mt-2 rounded-lg border border-teal-500 bg-teal-500/10 px-3 py-2 text-sm text-teal-200">
                POD OTP: <strong>{issuedOtp}</strong> — share with the customer.
              </p>
            ) : null}
            {canDelivery ? (
              <div className="mt-3 space-y-3">
                {deliveryActionsFor(delivery.status).includes('assign-rider') ? (
                  <div className="flex flex-wrap gap-2">
                    <input aria-label="Rider name" value={rider.name}
                      onChange={(e) => setRider({ ...rider, name: e.target.value })}
                      placeholder="Rider name" className={inputClass} />
                    <input aria-label="Rider phone" value={rider.phone}
                      onChange={(e) => setRider({ ...rider, phone: e.target.value })}
                      placeholder="Rider phone (optional)" className={inputClass} />
                    <button type="button" className={btn} disabled={pending}
                      onClick={() => run(() => assignRiderAction(
                        delivery.id, rider.name, rider.phone))}>Assign rider</button>
                  </div>
                ) : null}
                <div className="flex flex-wrap gap-2">
                  {deliveryActionsFor(delivery.status).includes('out-for-delivery') ? (
                    <button type="button" className={btn} disabled={pending}
                      onClick={() => run(() => outForDeliveryAction(delivery.id))}>
                      Out for delivery</button>
                  ) : null}
                  {deliveryActionsFor(delivery.status).includes('pod-otp') ? (
                    <button type="button" className={btn} disabled={pending}
                      onClick={() => run(() => podOtpAction(delivery.id),
                        (r) => { if (r.otp) setIssuedOtp(r.otp); })}>
                      Issue POD OTP</button>
                  ) : null}
                  {deliveryActionsFor(delivery.status).includes('rto-received') ? (
                    <button type="button" className={btn} disabled={pending}
                      onClick={() => run(() => rtoReceivedAction(delivery.id))}>
                      RTO received</button>
                  ) : null}
                </div>
                {deliveryActionsFor(delivery.status).includes('delivered') ? (
                  <div className="flex flex-wrap gap-2">
                    <input aria-label="POD recipient" value={pod.recipientName}
                      onChange={(e) => setPod({ ...pod, recipientName: e.target.value })}
                      placeholder="Recipient name" className={inputClass} />
                    <input aria-label="POD OTP" value={pod.otp}
                      onChange={(e) => setPod({ ...pod, otp: e.target.value })}
                      placeholder="OTP from customer" className={inputClass} />
                    <input aria-label="POD signature reference" value={pod.signatureRef}
                      onChange={(e) => setPod({ ...pod, signatureRef: e.target.value })}
                      placeholder="Signature ref (instead of OTP)" className={inputClass} />
                    <input aria-label="POD photo reference" value={pod.photoRef}
                      onChange={(e) => setPod({ ...pod, photoRef: e.target.value })}
                      placeholder="Photo ref (instead of OTP)" className={inputClass} />
                    <button type="button" className={btn} disabled={pending}
                      onClick={() => run(() => deliveredAction(delivery.id, pod))}>
                      Mark delivered (POD)</button>
                  </div>
                ) : null}
                {deliveryActionsFor(delivery.status).includes('failed') ? (
                  <div className="flex flex-wrap gap-2">
                    <input aria-label="Failure reason" value={failReason}
                      onChange={(e) => setFailReason(e.target.value)}
                      placeholder="Failure reason" className={inputClass} />
                    <button type="button" className={btn} disabled={pending}
                      onClick={() => run(() => failedAction(delivery.id, failReason))}>
                      Mark failed</button>
                  </div>
                ) : null}
                {deliveryActionsFor(delivery.status).includes('rto') ? (
                  <div className="flex flex-wrap gap-2">
                    <input aria-label="RTO reason" value={rtoReason}
                      onChange={(e) => setRtoReason(e.target.value)}
                      placeholder="RTO reason" className={inputClass} />
                    <button type="button" className={btn} disabled={pending}
                      onClick={() => run(() => rtoAction(delivery.id, rtoReason))}>
                      Initiate RTO</button>
                  </div>
                ) : null}
              </div>
            ) : (
              <p className="mt-2 text-xs text-slate-400">
                Delivery actions need orders.delivery.write (or legacy orders.write).
              </p>
            )}
            {codForDelivery ? (
              <div className="mt-3 border-t border-slate-800 pt-3">
                <p className="text-sm">
                  COD: {codForDelivery.status} · due {inr(codForDelivery.amountDue)}
                  {' · '}collected {inr(codForDelivery.amountCollected)}
                  {codForDelivery.method ? ` · ${codForDelivery.method}` : ''}
                </p>
                {canSettlementWrite && codRecordable(codForDelivery) ? (
                  <div className="mt-2 flex flex-wrap gap-2">
                    <input aria-label="COD amount collected" type="number" min="0" step="any"
                      value={codForm.amount}
                      onChange={(e) => setCodForm({ ...codForm, amount: e.target.value })}
                      placeholder="Amount collected ₹" className={inputClass} />
                    <select aria-label="COD method" value={codForm.method}
                      onChange={(e) => setCodForm({ ...codForm, method: e.target.value })}
                      className={inputClass}>
                      {['CASH', 'UPI', 'CARD', 'BANK'].map((m) => (
                        <option key={m} value={m}>{m}</option>
                      ))}
                    </select>
                    <input aria-label="COD reference" value={codForm.reference}
                      onChange={(e) => setCodForm({ ...codForm, reference: e.target.value })}
                      placeholder="Reference (optional)" className={inputClass} />
                    <button type="button" className={btn} disabled={pending}
                      onClick={() => run(() => codCollectionAction(
                        delivery.id, Number(codForm.amount), codForm.method,
                        codForm.reference))}>Record COD collection</button>
                  </div>
                ) : !canSettlementWrite && codRecordable(codForDelivery) ? (
                  <p className="mt-1 text-xs text-slate-400">
                    Recording COD needs orders.settlement.write.
                  </p>
                ) : null}
              </div>
            ) : delivery.codAmountDue > 0 && !data.codError ? (
              <p className="mt-3 text-sm text-amber-300">
                COD due {inr(delivery.codAmountDue)} but no collection record
                was loaded for this delivery — recording will fail until the
                backend creates one.
              </p>
            ) : null}
          </div>
        ) : null}
      </section>

      <section className={sectionClass}>
        <h2 className={heading}>Courier settlement</h2>
        <SectionErrorNote error={data.settlementsError} what="settlements" permission="orders.read" />
        {!data.settlementsError && data.settlements.length === 0 ? (
          <p className="text-sm text-slate-400">No settlements yet.</p>
        ) : data.settlements.length > 0 ? (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead><tr><th>Courier</th><th>Remittance</th><th>Expected</th><th>Remitted</th><th>Shortage</th><th>Status</th><th /></tr></thead>
              <tbody>
                {data.settlements.map((s) => (
                  <tr key={s.id} className="border-t border-slate-800">
                    <td className="py-2">{s.courier}</td><td>{s.remittanceReference}</td>
                    <td>{inr(s.expectedAmount)}</td><td>{inr(s.remittedAmount)}</td>
                    <td>{inr(s.shortageAmount)}</td><td>{s.status}</td>
                    <td>{canSettlementApprove && settlementApprovable(s.status) ? (
                      <button type="button" className={btn} disabled={pending}
                        onClick={() => run(() => approveSettlementAction(s.id))}>
                        Approve</button>
                    ) : null}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : null}
        {!canSettlementApprove ? (
          <p className="mt-2 text-xs text-slate-400">
            Approving a settlement needs orders.settlement.approve, and the
            creator cannot approve their own (maker-checker).
          </p>
        ) : null}
      </section>

      <section className={sectionClass}>
        <h2 className={heading}>Returns pickups</h2>
        <SectionErrorNote error={data.pickupsError} what="pickups" permission="orders.read" />
        {!data.pickupsError && data.pickups.length === 0 ? (
          <p className="text-sm text-slate-400">No pickups scheduled.</p>
        ) : data.pickups.length > 0 ? (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead><tr><th>Type</th><th>Status</th><th>Courier</th><th>Failure</th><th /></tr></thead>
              <tbody>
                {data.pickups.map((p) => (
                  <tr key={p.id} className="border-t border-slate-800">
                    <td className="py-2">{p.pickupType}</td><td>{p.status}</td>
                    <td>{p.courier ?? '—'}</td><td>{p.failureReason ?? '—'}</td>
                    <td>{canDelivery && pickupConfirmable(p.status) ? (
                      <button type="button" className={btn} disabled={pending}
                        onClick={() => run(() => confirmPickupAction(p.id))}>
                        Confirm picked up</button>
                    ) : null}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : null}
      </section>
    </div>
  );
}
