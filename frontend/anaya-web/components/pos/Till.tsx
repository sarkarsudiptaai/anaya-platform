// The till — interactive POS screen (day step 2). Client component: search
// input, line editing, payment panel. All mutations go through Server
// Actions (components/pos/actions.ts), so the token never reaches the
// browser. Totals shown here come from the server state (the API derives
// them); this component never types a total.
//
// Wording and figures follow day/sell.html: "Scan or pick the goods, take
// the payment, hand over the bill." Colgate ₹99 · Toor Dal ₹165 · Amul
// Milk ₹66, one of each is the ₹330 bill. Customer: Meera Joshi, a
// regular — customer linking is not wired in v1, so the till sells
// walk-in and the receipt says so.
'use client';

import { useEffect, useRef, useState, useTransition } from 'react';

import Dashlet from '@/components/ui/Dashlet';
import StatusPill from '@/components/ui/StatusPill';
import type { DaySession, Sale } from '@/lib/api';
import type { SaleLine, SalePayment } from '@/lib/pos-api';
import {
  addLine,
  addPayment,
  completeSaleAction,
  removeLine,
  replaceLine,
  searchProductsAction,
  startSale,
  voidSaleAction,
  type ProductHit,
  type TillMode,
} from './actions';
import { changeDue, formatInr, paidTotal } from './totals';

const PAYMENT_METHODS = ['CASH', 'UPI', 'CARD'] as const;
type PaymentMethod = (typeof PAYMENT_METHODS)[number];

const VOID_REASONS = [
  { code: 'CUSTOMER_LEFT', label: 'Customer left' },
  { code: 'WRONG_ITEM', label: 'Wrong item' },
  { code: 'DAMAGED_GOODS', label: 'Damaged goods' },
  { code: 'OTHER', label: 'Other' },
];

export type TillProps = {
  mode: TillMode;
  session: DaySession;
  billsToday: Sale[];
  /** User id (live, from the token) or the demo cashier's name. */
  currentUser: string;
};

type Receipt = {
  sale: Sale;
  lines: SaleLine[];
  payments: SalePayment[];
};

const inputClass =
  'w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btnPrimary =
  'rounded-lg bg-teal-500 px-4 py-2.5 font-semibold text-[#0b1220] hover:bg-teal-400 disabled:cursor-not-allowed disabled:opacity-40';
const btnSecondary =
  'rounded-lg border border-teal-500/60 px-4 py-2 font-medium text-teal-300 hover:bg-teal-500/10 disabled:cursor-not-allowed disabled:opacity-40';

function shortId(id: string): string {
  return id.length > 8 ? `${id.slice(0, 8)}…` : id;
}

export default function Till({ mode, session, billsToday, currentUser }: TillProps) {
  const [sale, setSale] = useState<Sale | null>(null);
  const [lines, setLines] = useState<SaleLine[]>([]);
  const [payments, setPayments] = useState<SalePayment[]>([]);
  const [bills, setBills] = useState<Sale[]>(billsToday);
  const [names, setNames] = useState<Record<string, string>>({});
  const [receipt, setReceipt] = useState<Receipt | null>(null);
  const [query, setQuery] = useState('');
  const [hits, setHits] = useState<ProductHit[]>([]);
  const [searching, setSearching] = useState(false);
  const [method, setMethod] = useState<PaymentMethod>('CASH');
  const [payAmount, setPayAmount] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [voiding, setVoiding] = useState<Sale | null>(null);
  const [voidReason, setVoidReason] = useState(VOID_REASONS[0].code);
  const [voidApprover, setVoidApprover] = useState('');
  const [isPending, startTransition] = useTransition();
  const searchTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const paid = paidTotal(payments);
  const grandTotal = sale?.grandTotal ?? 0;
  const remaining = Math.max(0, grandTotal - paid);
  const canComplete =
    sale !== null &&
    sale.status === 'DRAFT' &&
    lines.length > 0 &&
    paid >= grandTotal &&
    grandTotal > 0;

  function applyState(state: {
    sale: Sale;
    lines: SaleLine[];
    payments: SalePayment[];
  }): void {
    setSale(state.sale);
    setLines(state.lines);
    setPayments(state.payments);
  }

  function run<T extends { ok: boolean; error?: string }>(
    work: () => Promise<T>,
    onOk: (result: T) => void,
  ): void {
    setError(null);
    startTransition(async () => {
      const result = await work();
      if (!result.ok) {
        setError(result.error ?? 'Something went wrong.');
        return;
      }
      onOk(result);
    });
  }

  // Debounced product search. All state updates happen inside the timer
  // callback (or the input handler), never synchronously in the effect.
  useEffect(() => {
    const q = query.trim();
    if (!q) return;
    searchTimer.current = setTimeout(async () => {
      setSearching(true);
      const result = await searchProductsAction(mode, q);
      setSearching(false);
      if (result.ok) setHits(result.items);
      else setError(result.error ?? 'Search failed.');
    }, 300);
    return () => {
      if (searchTimer.current) clearTimeout(searchTimer.current);
    };
  }, [query, mode]);

  function handleQueryChange(value: string): void {
    setQuery(value);
    if (!value.trim()) {
      setHits([]);
      setSearching(false);
    }
  }

  function handleNewSale(): void {
    setReceipt(null);
    run(() => startSale(mode, session), (r) => {
      if (r.state) applyState(r.state);
    });
  }

  function handleAddProduct(hit: ProductHit): void {
    if (!sale) return;
    setNames((prev) => ({ ...prev, [hit.skuId]: hit.name }));
    setQuery('');
    setHits([]);
    run(() => addLine(mode, sale.id, { skuId: hit.skuId, qty: 1, discount: 0 }), (r) => {
      if (r.state) applyState(r.state);
    });
  }

  function handleQty(line: SaleLine, nextQty: number): void {
    if (!sale || nextQty < 1) return;
    run(
      () => replaceLine(mode, sale.id, line, { qty: nextQty, discount: line.discount }),
      (r) => {
        if (r.state) applyState(r.state);
      },
    );
  }

  function handleDiscount(line: SaleLine, raw: string): void {
    if (!sale) return;
    const discount = Number(raw);
    if (!Number.isFinite(discount)) return;
    run(
      () => replaceLine(mode, sale.id, line, { qty: line.qty, discount }),
      (r) => {
        if (r.state) applyState(r.state);
      },
    );
  }

  function handleRemoveLine(line: SaleLine): void {
    if (!sale) return;
    run(() => removeLine(mode, sale.id, line.id), (r) => {
      if (r.state) applyState(r.state);
    });
  }

  function handlePay(): void {
    if (!sale) return;
    const amount = Number(payAmount);
    if (!Number.isFinite(amount) || amount <= 0) {
      setError('Payment must be more than zero.');
      return;
    }
    run(() => addPayment(mode, sale.id, { method, amount }), (r) => {
      if (r.state) {
        applyState(r.state);
        setPayAmount('');
      }
    });
  }

  function handleComplete(): void {
    if (!sale) return;
    run(() => completeSaleAction(mode, sale.id), (r) => {
      if (r.state) {
        setReceipt({
          sale: r.state.sale,
          lines: r.state.lines,
          payments: r.state.payments,
        });
        applyState(r.state);
        if (r.todaySales) setBills(r.todaySales);
      }
    });
  }

  function handleVoidConfirm(): void {
    if (!voiding) return;
    const target = voiding;
    run(
      () => voidSaleAction(mode, target.id, voidReason, voidApprover.trim()),
      (r) => {
        if (r.todaySales) setBills(r.todaySales);
        if (receipt && receipt.sale.id === target.id) setReceipt(null);
        if (sale && sale.id === target.id) {
          // The voided bill leaves the till — ready for the next customer.
          setSale(null);
          setLines([]);
          setPayments([]);
        }
        setVoiding(null);
        setVoidApprover('');
      },
    );
  }

  const lineName = (line: SaleLine): string =>
    names[line.skuId] ?? shortId(line.skuId);

  return (
    <div>
      <div className="mb-4 flex flex-wrap items-center gap-3 rounded-lg border border-[#1e293b] bg-[#111a2e] px-4 py-3 text-sm text-slate-300">
        <span>
          <b className="text-white">Till 1</b> · Main Road
        </span>
        <span>
          Opened {new Date(session.openedAt).toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' })}
        </span>
        <span>Opening cash {formatInr(session.openingCash)}</span>
        <span className="ml-auto text-slate-400">You: {shortId(currentUser)}</span>
      </div>

      {error ? (
        <p role="alert" className="mb-4 rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
          {error}
        </p>
      ) : null}

      {receipt ? (
        <Dashlet
          title={`Receipt — ${receipt.sale.invoiceNumber}`}
          pill={{ label: receipt.sale.status, tone: 'green' }}
        >
          <table className="w-full text-sm">
            <thead>
              <tr className="text-left text-slate-400">
                <th className="py-1">Goods</th>
                <th className="py-1">Price</th>
                <th className="py-1">How many</th>
                <th className="py-1 text-right">Total</th>
              </tr>
            </thead>
            <tbody>
              {receipt.lines.map((l) => (
                <tr key={l.id} className="border-t border-slate-800">
                  <td className="py-2">{lineName(l)}</td>
                  <td className="py-2">{formatInr(l.unitPrice)}</td>
                  <td className="py-2">{l.qty}</td>
                  <td className="py-2 text-right">{formatInr(l.lineTotal)}</td>
                </tr>
              ))}
              <tr className="border-t border-slate-800 font-semibold">
                <td className="py-2">Bill total</td>
                <td />
                <td />
                <td className="py-2 text-right">{formatInr(receipt.sale.grandTotal)}</td>
              </tr>
            </tbody>
          </table>
          <p className="mt-2 text-sm text-slate-300">
            Paid {formatInr(paidTotal(receipt.payments))}
            {changeDue(receipt.sale.grandTotal, paidTotal(receipt.payments)) > 0
              ? ` · Change ${formatInr(changeDue(receipt.sale.grandTotal, paidTotal(receipt.payments)))}`
              : ''}
            {' · '}
            {receipt.payments.map((p) => p.method).join(', ')}
          </p>
          {mode === 'demo' ? (
            <p className="mt-2 text-sm font-semibold text-amber-300">
              Demo — not a real sale
            </p>
          ) : null}
          <div className="mt-4 flex flex-wrap gap-2">
            <button type="button" className={btnPrimary} onClick={handleNewSale} disabled={isPending}>
              New sale
            </button>
            <button
              type="button"
              className={btnSecondary}
              onClick={() => setVoiding(receipt.sale)}
              disabled={isPending}
            >
              Void this sale
            </button>
          </div>
        </Dashlet>
      ) : sale === null ? (
        <Dashlet title="Start selling">
          <p className="text-sm text-slate-300">
            Scan or pick the goods, take the payment, hand over the bill.
          </p>
          <button type="button" className={`${btnPrimary} mt-3`} onClick={handleNewSale} disabled={isPending}>
            New sale
          </button>
        </Dashlet>
      ) : (
        <div className="grid grid-cols-1 gap-3 lg:grid-cols-5">
          <div className="lg:col-span-3">
            <Dashlet title={`Bill ${sale.invoiceNumber}`} pill={{ label: sale.status, tone: 'blue' }}>
              <label htmlFor="till-search" className="mb-1 block text-sm font-medium text-slate-300">
                Search goods
              </label>
              <input
                id="till-search"
                type="search"
                value={query}
                onChange={(e) => handleQueryChange(e.target.value)}
                placeholder="Type a product name — Colgate, Toor Dal, Amul Milk…"
                className={inputClass}
                autoComplete="off"
              />
              {searching ? (
                <p className="mt-2 text-sm text-slate-400">Searching…</p>
              ) : hits.length > 0 ? (
                <ul className="mt-2 divide-y divide-slate-800 rounded-lg border border-[#1e293b]">
                  {hits.map((hit) => (
                    <li key={hit.skuId}>
                      <button
                        type="button"
                        className="flex w-full items-center justify-between px-3 py-2 text-left text-sm hover:bg-slate-800"
                        onClick={() => handleAddProduct(hit)}
                        disabled={isPending}
                      >
                        <span>
                          {hit.name}
                          <span className="ml-2 text-slate-500">{hit.skuCode}</span>
                        </span>
                        <span className="text-slate-300">
                          {hit.price !== undefined ? formatInr(hit.price) : 'price at till'}
                        </span>
                      </button>
                    </li>
                  ))}
                </ul>
              ) : query.trim() ? (
                <p className="mt-2 text-sm text-slate-400">No goods match that name.</p>
              ) : (
                <p className="mt-2 text-sm text-slate-400">
                  Prices come from Pricing at sale time — the charged price stands.
                </p>
              )}

              {lines.length === 0 ? (
                <p className="mt-4 text-sm text-slate-400">No goods on this bill yet.</p>
              ) : (
                <table className="mt-4 w-full text-sm">
                  <thead>
                    <tr className="text-left text-slate-400">
                      <th className="py-1">Goods</th>
                      <th className="py-1">Price</th>
                      <th className="py-1">How many</th>
                      <th className="py-1">Discount</th>
                      <th className="py-1 text-right">Total</th>
                      <th className="py-1" aria-label="Remove" />
                    </tr>
                  </thead>
                  <tbody>
                    {lines.map((line) => (
                      <tr key={line.id} className="border-t border-slate-800 align-top">
                        <td className="py-2">{lineName(line)}</td>
                        <td className="py-2">{formatInr(line.unitPrice)}</td>
                        <td className="py-2">
                          <span className="inline-flex items-center gap-1">
                            <button
                              type="button"
                              aria-label={`One fewer ${lineName(line)}`}
                              className="h-7 w-7 rounded border border-[#334155] text-slate-300 hover:bg-slate-800 disabled:opacity-40"
                              onClick={() => handleQty(line, line.qty - 1)}
                              disabled={isPending || line.qty <= 1}
                            >
                              −
                            </button>
                            <span className="w-6 text-center">{line.qty}</span>
                            <button
                              type="button"
                              aria-label={`One more ${lineName(line)}`}
                              className="h-7 w-7 rounded border border-[#334155] text-slate-300 hover:bg-slate-800 disabled:opacity-40"
                              onClick={() => handleQty(line, line.qty + 1)}
                              disabled={isPending}
                            >
                              +
                            </button>
                          </span>
                        </td>
                        <td className="py-2">
                          <input
                            type="number"
                            min={0}
                            max={line.qty * line.unitPrice}
                            step="1"
                            defaultValue={line.discount}
                            key={`${line.id}-${line.discount}`}
                            aria-label={`Discount on ${lineName(line)}`}
                            className="w-20 rounded border border-[#334155] bg-[#0b1220] px-2 py-1 text-sm text-white"
                            onBlur={(e) => {
                              if (Number(e.target.value) !== line.discount) {
                                handleDiscount(line, e.target.value);
                              }
                            }}
                          />
                        </td>
                        <td className="py-2 text-right">{formatInr(line.lineTotal)}</td>
                        <td className="py-2 text-right">
                          <button
                            type="button"
                            aria-label={`Remove ${lineName(line)}`}
                            className="rounded px-2 py-1 text-sm text-red-300 hover:bg-red-950 disabled:opacity-40"
                            onClick={() => handleRemoveLine(line)}
                            disabled={isPending}
                          >
                            ✕
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </Dashlet>
          </div>

          <div className="lg:col-span-2">
            <Dashlet title="Take the payment">
              <dl className="space-y-1 text-sm">
                <div className="flex justify-between">
                  <dt className="text-slate-400">Subtotal</dt>
                  <dd>{formatInr(sale.subtotal)}</dd>
                </div>
                {sale.discountTotal > 0 ? (
                  <div className="flex justify-between">
                    <dt className="text-slate-400">Discount</dt>
                    <dd>−{formatInr(sale.discountTotal)}</dd>
                  </div>
                ) : null}
                {sale.taxTotal > 0 ? (
                  <div className="flex justify-between">
                    <dt className="text-slate-400">Tax</dt>
                    <dd>{formatInr(sale.taxTotal)}</dd>
                  </div>
                ) : null}
                <div className="flex justify-between border-t border-slate-800 pt-1 text-base font-semibold">
                  <dt>Bill total</dt>
                  <dd>{formatInr(sale.grandTotal)}</dd>
                </div>
                <div className="flex justify-between">
                  <dt className="text-slate-400">Paid</dt>
                  <dd>{formatInr(paid)}</dd>
                </div>
                <div className="flex justify-between">
                  <dt className="text-slate-400">Still to pay</dt>
                  <dd>{formatInr(remaining)}</dd>
                </div>
              </dl>

              <div className="mt-4 flex gap-2" role="group" aria-label="Payment method">
                {PAYMENT_METHODS.map((m) => (
                  <button
                    key={m}
                    type="button"
                    aria-pressed={method === m}
                    onClick={() => setMethod(m)}
                    className={`flex-1 rounded-lg border px-3 py-2 text-sm font-semibold ${
                      method === m
                        ? 'border-teal-500 bg-teal-500/15 text-teal-300'
                        : 'border-[#334155] text-slate-300 hover:bg-slate-800'
                    }`}
                  >
                    {m === 'CASH' ? 'Cash' : m === 'UPI' ? 'UPI' : 'Card'}
                  </button>
                ))}
              </div>

              <label htmlFor="pay-amount" className="mb-1 mt-3 block text-sm font-medium text-slate-300">
                Amount
              </label>
              <div className="flex gap-2">
                <input
                  id="pay-amount"
                  type="number"
                  min={1}
                  step="1"
                  value={payAmount}
                  onChange={(e) => setPayAmount(e.target.value)}
                  placeholder={remaining > 0 ? `₹${remaining}` : '0'}
                  className={inputClass}
                />
                {remaining > 0 ? (
                  <button
                    type="button"
                    className={btnSecondary}
                    onClick={() => setPayAmount(String(remaining))}
                  >
                    Full
                  </button>
                ) : null}
              </div>
              <button
                type="button"
                className={`${btnPrimary} mt-3 w-full`}
                onClick={handlePay}
                disabled={isPending || sale.status !== 'DRAFT'}
              >
                Take payment
              </button>

              {payments.length > 0 ? (
                <ul className="mt-3 space-y-1 text-sm text-slate-300">
                  {payments.map((p) => (
                    <li key={p.id} className="flex justify-between border-t border-slate-800 pt-1">
                      <span>
                        {p.method} · {p.status}
                      </span>
                      <span>{formatInr(p.amount)}</span>
                    </li>
                  ))}
                </ul>
              ) : null}

              <button
                type="button"
                className={`${btnPrimary} mt-4 w-full`}
                onClick={handleComplete}
                disabled={isPending || !canComplete}
              >
                Complete sale
              </button>
              {!canComplete && lines.length > 0 ? (
                <p className="mt-2 text-sm text-slate-400">
                  {paid < grandTotal
                    ? `Still to pay ${formatInr(remaining)} before the sale can complete.`
                    : 'Add at least one line to complete the sale.'}
                </p>
              ) : null}
              <p className="mt-2 text-sm text-slate-400">
                Overpayment is allowed — the extra comes back as change.
              </p>
            </Dashlet>
          </div>
        </div>
      )}

      <div className="mt-4">
        <Dashlet title="Bills today">
          {bills.length === 0 ? (
            <p className="text-sm text-slate-400">No completed bills yet today.</p>
          ) : (
            <ul className="divide-y divide-slate-800 text-sm">
              {bills.map((b) => (
                <li key={b.id} className="flex flex-wrap items-center gap-2 py-2">
                  <span className="font-medium">{b.invoiceNumber}</span>
                  <span className="text-slate-400">{formatInr(b.grandTotal)}</span>
                  <StatusPill tone={b.status === 'COMPLETED' ? 'green' : 'red'}>
                    {b.status}
                  </StatusPill>
                  {b.status === 'COMPLETED' ? (
                    <button
                      type="button"
                      className="ml-auto rounded border border-red-900 px-2 py-1 text-xs text-red-300 hover:bg-red-950 disabled:opacity-40"
                      onClick={() => setVoiding(b)}
                      disabled={isPending}
                    >
                      Void
                    </button>
                  ) : null}
                </li>
              ))}
            </ul>
          )}
        </Dashlet>
      </div>

      {voiding ? (
        <div
          role="dialog"
          aria-modal="true"
          aria-label={`Void ${voiding.invoiceNumber}`}
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4"
        >
          <div className="w-full max-w-md rounded-xl border border-[#1e293b] bg-[#111a2e] p-5">
            <h2 className="text-lg font-semibold text-white">
              Void {voiding.invoiceNumber} — {formatInr(voiding.grandTotal)}
            </h2>
            <p className="mt-1 text-sm text-slate-400">
              A void is recorded, never deleted. The person approving it must
              be a different person from you.
            </p>
            <label htmlFor="void-reason" className="mb-1 mt-4 block text-sm font-medium text-slate-300">
              Reason
            </label>
            <select
              id="void-reason"
              value={voidReason}
              onChange={(e) => setVoidReason(e.target.value)}
              className={inputClass}
            >
              {VOID_REASONS.map((r) => (
                <option key={r.code} value={r.code}>
                  {r.label}
                </option>
              ))}
            </select>
            <label htmlFor="void-approver" className="mb-1 mt-3 block text-sm font-medium text-slate-300">
              {mode === 'demo' ? 'Approver’s name' : 'Approver’s user ID'}
            </label>
            <input
              id="void-approver"
              type="text"
              value={voidApprover}
              onChange={(e) => setVoidApprover(e.target.value)}
              placeholder={mode === 'demo' ? 'e.g. Store Manager' : 'Paste the approver’s user ID'}
              className={inputClass}
              autoComplete="off"
            />
            <p className="mt-1 text-xs text-slate-500">
              You are {shortId(currentUser)}. The approver must be someone else.
            </p>
            {error ? (
              <p role="alert" className="mt-3 rounded-lg border border-red-900 bg-red-950/60 px-3 py-2 text-sm text-red-200">
                {error}
              </p>
            ) : null}
            <div className="mt-4 flex gap-2">
              <button
                type="button"
                className="flex-1 rounded-lg bg-red-600 px-4 py-2.5 font-semibold text-white hover:bg-red-500 disabled:opacity-40"
                onClick={handleVoidConfirm}
                disabled={isPending || !voidApprover.trim()}
              >
                Void this sale
              </button>
              <button
                type="button"
                className={btnSecondary}
                onClick={() => {
                  setVoiding(null);
                  setVoidApprover('');
                  setError(null);
                }}
              >
                Keep it
              </button>
            </div>
          </div>
        </div>
      ) : null}
    </div>
  );
}
