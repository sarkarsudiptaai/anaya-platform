// Step 4 — exactly one outcome: restock, refund, exchange or disposal.
// Then close the return. The guards here mirror the Returns rules; the
// service enforces them again, so a refused step shows its plain reason.
'use client';

import { useState } from 'react';

import Dashlet from '@/components/ui/Dashlet';
import StatusPill from '@/components/ui/StatusPill';
import {
  approveRefundAction,
  closeReturnAction,
  createExchangeAction,
  createRefundAction,
  failRefundAction,
  getReplacementPriceAction,
  markDisposedAction,
  markRestockedAction,
  processRefundAction,
  searchSkusAction,
} from './actions';
import {
  DEMO_EXCHANGE_SKUS,
  DEMO_SKU_PRICES,
  demoApproveRefund,
  demoCloseReturn,
  demoCreateExchange,
  demoCreateRefund,
  demoFailRefund,
  demoMarkDisposed,
  demoMarkRestocked,
  demoProcessRefund,
} from './demo-return';
import { formatInr } from './format';
import { exchangeWorking, refundValueSource } from '@/lib/refund-value';
import type { ReturnDoc, SaleWithLines } from '@/lib/returns-api';

const METHODS = ['UPI', 'CASH', 'CARD', 'BANK'] as const;
// Slice 10 Part B: refund to udhaar/points only for an identified
// customer on the return; the leg posts via the Customer consumer.
const CUSTOMER_METHODS = ['UDHAAR', 'POINTS'] as const;

const inputClass =
  'w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';

function refundTone(status: string): 'green' | 'amber' | 'red' | 'blue' | 'neutral' {
  if (status === 'PROCESSED') return 'green';
  if (status === 'APPROVED') return 'blue';
  if (status === 'FAILED') return 'red';
  return 'amber';
}

export default function OutcomePanel({
  sale,
  demo,
  doc,
  onDoc,
  onError,
}: {
  sale: SaleWithLines;
  demo: boolean;
  doc: ReturnDoc;
  onDoc: (doc: ReturnDoc) => void;
  onError: (message: string) => void;
}) {
  const [busy, setBusy] = useState(false);
  const [refundAmount, setRefundAmount] = useState<number>(() =>
    refundValueSource.valueFor(sale, doc),
  );
  const [refundMethod, setRefundMethod] = useState<string>(
    sale.payments[0]?.method ?? 'UPI',
  );
  const [returnedValue, setReturnedValue] = useState<number>(() =>
    refundValueSource.valueFor(sale, doc),
  );
  const [search, setSearch] = useState('');
  const [searchResults, setSearchResults] = useState<
    { id: string; name: string; skuCode: string }[]
  >([]);
  const [pickedSku, setPickedSku] = useState<{
    id: string;
    name: string;
  } | null>(null);
  const [exchangeQty, setExchangeQty] = useState(1);
  /** The replacement's price, looked up when it is picked — never typed. */
  const [replacementPrice, setReplacementPrice] = useState<{
    skuId: string;
    unitPrice: number;
  } | null>(null);
  const [priceLoading, setPriceLoading] = useState(false);
  const [priceError, setPriceError] = useState<string | null>(null);

  const status = doc.return.status;
  const isOutcome =
    status === 'RESTOCKED' ||
    status === 'EXCHANGED' ||
    status === 'REFUNDED' ||
    status === 'DISPOSED';
  const allAccounted = doc.lines.every(
    (l) => l.qtyRestocked + l.qtyDisposed === l.qtyReturned,
  );
  const somethingRestocked = doc.lines.some((l) => l.qtyRestocked > 0);
  const hasRestock = doc.inspections.some((i) => i.result === 'RESTOCK');
  const hasDispose = doc.inspections.some((i) => i.result === 'DISPOSE');
  const outstandingRefund = doc.refunds.some(
    (r) => r.status === 'PENDING' || r.status === 'APPROVED',
  );
  const restockOk =
    hasRestock && allAccounted && somethingRestocked && !outstandingRefund;
  const disposeOk =
    hasDispose && allAccounted && !somethingRestocked && !outstandingRefund;
  const value = refundValueSource.valueFor(sale, doc);
  /** The exchange working, once the replacement's price is known. */
  const working =
    pickedSku && replacementPrice?.skuId === pickedSku.id
      ? exchangeWorking(replacementPrice.unitPrice, exchangeQty, value)
      : null;

  async function run(
    fn: () => Promise<{ ok: boolean; error?: string; doc?: ReturnDoc }>,
  ): Promise<void> {
    setBusy(true);
    try {
      const result = await fn();
      if (!result.ok || !result.doc) {
        onError(result.error ?? 'That step could not be done.');
        return;
      }
      onDoc(result.doc);
    } finally {
      setBusy(false);
    }
  }

  async function restock(): Promise<void> {
    if (demo) {
      const result = demoMarkRestocked(doc);
      if (!result.ok) {
        onError(result.error);
        return;
      }
      onDoc(result.doc);
      return;
    }
    await run(() => markRestockedAction(doc.return.id));
  }

  async function dispose(): Promise<void> {
    if (demo) {
      const result = demoMarkDisposed(doc);
      if (!result.ok) {
        onError(result.error);
        return;
      }
      onDoc(result.doc);
      return;
    }
    await run(() => markDisposedAction(doc.return.id));
  }

  async function createRefund(): Promise<void> {
    if (demo) {
      const result = demoCreateRefund(doc, {
        amount: refundAmount,
        method: refundMethod,
        returnedValue,
      });
      if (!result.ok) {
        onError(result.error);
        return;
      }
      onDoc(result.doc);
      return;
    }
    await run(() =>
      createRefundAction(doc.return.id, {
        amount: refundAmount,
        method: refundMethod,
        returnedValue,
      }),
    );
  }

  async function refundStep(
    refundId: string,
    step: 'approve' | 'process' | 'fail',
  ): Promise<void> {
    if (demo) {
      const result =
        step === 'approve'
          ? demoApproveRefund(doc, refundId)
          : step === 'process'
            ? demoProcessRefund(doc, refundId)
            : demoFailRefund(doc, refundId);
      if (!result.ok) {
        onError(result.error);
        return;
      }
      onDoc(result.doc);
      return;
    }
    await run(() =>
      step === 'approve'
        ? approveRefundAction(doc.return.id, refundId)
        : step === 'process'
          ? processRefundAction(doc.return.id, refundId)
          : failRefundAction(doc.return.id, refundId),
    );
  }

  async function searchGoods(): Promise<void> {
    const result = await searchSkusAction(search);
    if (!result.ok || !result.skus) {
      onError(result.error ?? 'Could not search the goods.');
      return;
    }
    setSearchResults(result.skus);
  }

  /**
   * Pick the replacement and look up its price — from Pricing live, from
   * the demo prices in demo mode. The price is never typed in. A stale
   * answer (another item picked while it was loading) is ignored: the
   * working only shows when the price belongs to the picked item.
   */
  async function pickSku(sku: { id: string; name: string }): Promise<void> {
    setPickedSku(sku);
    setReplacementPrice(null);
    setPriceError(null);
    if (demo) {
      const unitPrice = DEMO_SKU_PRICES[sku.id];
      if (unitPrice === undefined) {
        setPriceError('No demo price for that item.');
        return;
      }
      setReplacementPrice({ skuId: sku.id, unitPrice });
      return;
    }
    setPriceLoading(true);
    try {
      const result = await getReplacementPriceAction(sku.id);
      if (!result.ok || result.unitPrice === undefined) {
        setPriceError(result.error ?? 'Could not get a price for that item.');
        return;
      }
      setReplacementPrice({ skuId: sku.id, unitPrice: result.unitPrice });
    } finally {
      setPriceLoading(false);
    }
  }

  async function exchange(): Promise<void> {
    if (!pickedSku || !working) {
      onError('Choose the replacement item first and wait for its price.');
      return;
    }
    if (demo) {
      const result = demoCreateExchange(doc, {
        newSkuId: pickedSku.id,
        qty: exchangeQty,
        priceDifference: working.difference,
      });
      if (!result.ok) {
        onError(result.error);
        return;
      }
      onDoc(result.doc);
      return;
    }
    await run(() =>
      createExchangeAction(doc.return.id, {
        newSkuId: pickedSku.id,
        qty: exchangeQty,
        priceDifference: working.difference,
      }),
    );
  }

  async function close(): Promise<void> {
    if (demo) {
      const result = demoCloseReturn(doc);
      if (!result.ok) {
        onError(result.error);
        return;
      }
      onDoc(result.doc);
      return;
    }
    await run(() => closeReturnAction(doc.return.id));
  }

  return (
    <div className="space-y-4">
      <p className="text-sm text-slate-400">
        A return takes exactly one outcome — restock, refund, exchange or
        disposal. Once it is done, the return is closed and never changed.
      </p>

      {!isOutcome ? (
        <div className="grid grid-cols-1 gap-3 lg:grid-cols-2">
          <Dashlet
            title="Restock — back on the shelf"
            pill={{ label: restockOk ? 'Ready' : 'Not yet', tone: restockOk ? 'green' : 'neutral' }}
          >
            <p className="text-sm text-slate-400">
              Needs a RESTOCK inspection, every line accounted for, and
              something marked to go back. Partly-restocked returns close as
              restocked, with the written-off part carried along.
            </p>
            {!restockOk ? (
              <p className="mt-2 text-sm text-warning-soft">
                {!hasRestock
                  ? 'Record a RESTOCK inspection first.'
                  : !allAccounted
                    ? 'Account for every line first.'
                    : !somethingRestocked
                      ? 'Nothing is marked to go back on the shelf.'
                      : 'A refund is still open — finish or fail it first.'}
              </p>
            ) : null}
            <button
              type="button"
              disabled={busy || !restockOk}
              onClick={() => void restock()}
              className="mt-3 rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
            >
              Restock the goods
            </button>
          </Dashlet>

          <Dashlet
            title="Dispose — write it off"
            pill={{ label: disposeOk ? 'Ready' : 'Not yet', tone: disposeOk ? 'green' : 'neutral' }}
          >
            <p className="text-sm text-slate-400">
              Needs a DISPOSE inspection, every line accounted for, and
              nothing marked to go back.
            </p>
            {!disposeOk ? (
              <p className="mt-2 text-sm text-warning-soft">
                {!hasDispose
                  ? 'Record a DISPOSE inspection first.'
                  : !allAccounted
                    ? 'Account for every line first.'
                    : somethingRestocked
                      ? 'Something is marked to go back — a disposal cannot restock anything.'
                      : 'A refund is still open — finish or fail it first.'}
              </p>
            ) : null}
            <button
              type="button"
              disabled={busy || !disposeOk}
              onClick={() => void dispose()}
              className="mt-3 rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
            >
              Dispose of the goods
            </button>
          </Dashlet>
        </div>
      ) : (
        <Dashlet
          title={`Outcome: ${status}`}
          pill={{ label: status, tone: 'green' }}
        >
          <p className="text-sm text-slate-400">
            This return&apos;s one outcome is done. Close it to finish — a
            closed return is never changed.
          </p>
          <button
            type="button"
            disabled={busy}
            onClick={() => void close()}
            className="mt-3 rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
          >
            Close the return
          </button>
        </Dashlet>
      )}

      {!isOutcome ? (
        <>
          <Dashlet title="Refund — money back">
            <p className="text-sm text-slate-400">
              The money goes back the same way it was paid. Approval is the
              fraud check: a refund is created, then approved, then
              processed — processing before approval is refused. The refund
              cannot go above the value of the goods coming back (
              {formatInr(value)} at the prices charged), counted across all
              refunds on this return. A failed refund frees its amount and
              frees the return. Value source: {refundValueSource.name} — a
              stored value can plug in here later, without changing the
              goods themselves.
            </p>
            {doc.refunds.map((refund) => (
              <div
                key={refund.id}
                className="mt-2 flex flex-wrap items-center justify-between gap-2 border-b border-slate-800 py-2 text-sm last:border-0"
              >
                <span>
                  {formatInr(refund.amount)} by {refund.method}{' '}
                  <StatusPill tone={refundTone(refund.status)}>
                    {refund.status}
                  </StatusPill>
                </span>
                <span className="flex gap-2">
                  {refund.status === 'PENDING' ? (
                    <button
                      type="button"
                      disabled={busy}
                      onClick={() => void refundStep(refund.id, 'approve')}
                      className="rounded-md border border-accent px-2 py-1 text-xs font-medium text-accent-soft disabled:opacity-50"
                    >
                      Approve
                    </button>
                  ) : null}
                  {refund.status === 'APPROVED' ? (
                    <button
                      type="button"
                      disabled={busy}
                      onClick={() => void refundStep(refund.id, 'process')}
                      className="rounded-md border border-accent px-2 py-1 text-xs font-medium text-accent-soft disabled:opacity-50"
                    >
                      Process — give the money back
                    </button>
                  ) : null}
                  {refund.status === 'PENDING' ||
                  refund.status === 'APPROVED' ? (
                    <button
                      type="button"
                      disabled={busy}
                      onClick={() => void refundStep(refund.id, 'fail')}
                      className="rounded-md border border-panel-border px-2 py-1 text-xs text-slate-300 disabled:opacity-50"
                    >
                      Mark failed
                    </button>
                  ) : null}
                </span>
              </div>
            ))}
            <div className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-3">
              <label className="text-sm">
                <span className="mb-1 block text-slate-400">
                  Amount to refund
                </span>
                <input
                  type="number"
                  min={0}
                  step={1}
                  value={refundAmount}
                  onChange={(event) =>
                    setRefundAmount(Math.max(0, Number(event.target.value) || 0))
                  }
                  className={inputClass}
                />
              </label>
              <label className="text-sm">
                <span className="mb-1 block text-slate-400">How</span>
                <select
                  value={refundMethod}
                  onChange={(event) => setRefundMethod(event.target.value)}
                  className={inputClass}
                >
                  {METHODS.map((m) => (
                    <option key={m} value={m}>
                      {m}
                    </option>
                  ))}
                  {doc.return.customerId
                    ? CUSTOMER_METHODS.map((m) => (
                        <option key={m} value={m}>
                          {m === 'UDHAAR' ? 'UDHAAR (reduce balance)' : 'POINTS'}
                        </option>
                      ))
                    : null}
                </select>
              </label>
              <label className="text-sm">
                <span className="mb-1 block text-slate-400">
                  Value of goods coming back (from the original bill)
                </span>
                <input
                  type="number"
                  min={0}
                  step={1}
                  value={returnedValue}
                  onChange={(event) =>
                    setReturnedValue(Math.max(0, Number(event.target.value) || 0))
                  }
                  className={inputClass}
                />
              </label>
            </div>
            <button
              type="button"
              disabled={busy}
              onClick={() => void createRefund()}
              className="mt-3 rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
            >
              Create refund — needs approval before it is processed
            </button>
          </Dashlet>

          <Dashlet title="Exchange — swap for other goods">
            <p className="text-sm text-slate-400">
              Give a replacement item instead of money. Its price is looked
              up when you pick it, and the difference is worked out against
              the value of the goods coming back — you confirm the working
              before the exchange is made. A negative price difference means
              the customer is owed money — the sign is the direction, not a
              mistake.
            </p>
            {doc.exchanges.map((exchange) => (
              <p key={exchange.id} className="mt-2 text-sm">
                Replacement {exchange.qty} ×{' '}
                {demo
                  ? (DEMO_EXCHANGE_SKUS.find((s) => s.id === exchange.newSkuId)?.name ?? 'item')
                  : exchange.newSkuId.slice(0, 8)}{' '}
                · price difference{' '}
                {exchange.priceDifference >= 0 ? '+' : ''}
                {formatInr(exchange.priceDifference)}
              </p>
            ))}
            {!demo ? (
              <>
                <div className="mt-3 flex max-w-xl gap-2">
                  <input
                    value={search}
                    onChange={(event) => setSearch(event.target.value)}
                    placeholder="Search the replacement by name…"
                    className={inputClass}
                  />
                  <button
                    type="button"
                    onClick={() => void searchGoods()}
                    className="shrink-0 rounded-lg border border-accent px-3 py-2 text-sm font-medium text-accent-soft"
                  >
                    Search
                  </button>
                </div>
                {searchResults.length > 0 ? (
                  <ul className="mt-2 max-w-xl space-y-1 text-sm">
                    {searchResults.map((s) => (
                      <li key={s.id}>
                        <button
                          type="button"
                          onClick={() => void pickSku({ id: s.id, name: s.name })}
                          className={`w-full rounded-md border px-3 py-2 text-left ${
                            pickedSku?.id === s.id
                              ? 'border-accent bg-accent/10'
                              : 'border-panel-border'
                          }`}
                        >
                          {s.name} · {s.skuCode}
                        </button>
                      </li>
                    ))}
                  </ul>
                ) : null}
              </>
            ) : (
              <label className="mt-3 block max-w-xl text-sm">
                <span className="mb-1 block text-slate-400">
                  Replacement item
                </span>
                <select
                  value={pickedSku?.id ?? ''}
                  onChange={(event) => {
                    const found = DEMO_EXCHANGE_SKUS.find(
                      (s) => s.id === event.target.value,
                    );
                    if (found) {
                      void pickSku({ id: found.id, name: found.name });
                    } else {
                      setPickedSku(null);
                      setReplacementPrice(null);
                      setPriceError(null);
                    }
                  }}
                  className={inputClass}
                >
                  <option value="">Choose…</option>
                  {DEMO_EXCHANGE_SKUS.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.name}
                    </option>
                  ))}
                </select>
              </label>
            )}
            {pickedSku ? (
              <div className="mt-3 max-w-xl space-y-3">
                <label className="block text-sm">
                  <span className="mb-1 block text-slate-400">Qty</span>
                  <input
                    type="number"
                    min={1}
                    step={1}
                    value={exchangeQty}
                    onChange={(event) =>
                      setExchangeQty(Math.max(1, Number(event.target.value) || 1))
                    }
                    className={`${inputClass} w-24`}
                  />
                </label>
                {priceLoading ? (
                  <p className="text-sm text-slate-400">
                    Looking up the price of {pickedSku.name}…
                  </p>
                ) : null}
                {priceError ? (
                  <p className="text-sm text-warning-soft">
                    {priceError}{' '}
                    <button
                      type="button"
                      onClick={() => void pickSku(pickedSku)}
                      className="underline"
                    >
                      Try again
                    </button>
                  </p>
                ) : null}
                {working && replacementPrice ? (
                  <div className="rounded-lg border border-panel-border bg-[#0b1220] p-3 text-sm">
                    <p>
                      Replacement: {exchangeQty} × {pickedSku.name} at{' '}
                      {formatInr(replacementPrice.unitPrice)} each ={' '}
                      {formatInr(working.replacementTotal)}
                    </p>
                    <p>
                      Goods coming back: {formatInr(value)} at the prices
                      charged on the bill
                    </p>
                    <p className="mt-1 font-medium text-white">
                      Price difference: {formatInr(working.replacementTotal)}{' '}
                      − {formatInr(value)} ={' '}
                      {formatInr(working.difference)}
                    </p>
                    <p className="text-slate-400">
                      {working.difference > 0
                        ? `The customer pays ${formatInr(working.difference)} more.`
                        : working.difference < 0
                          ? `The customer is owed ${formatInr(-working.difference)} back.`
                          : 'Even swap — nobody owes anything.'}
                    </p>
                  </div>
                ) : null}
                <button
                  type="button"
                  disabled={busy || priceLoading || !working}
                  onClick={() => void exchange()}
                  className="rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
                >
                  {working
                    ? working.difference > 0
                      ? `Exchange for ${pickedSku.name} — customer pays ${formatInr(working.difference)}`
                      : working.difference < 0
                        ? `Exchange for ${pickedSku.name} — customer is owed ${formatInr(-working.difference)}`
                        : `Exchange for ${pickedSku.name} — even swap`
                    : `Exchange for ${pickedSku.name}`}
                </button>
              </div>
            ) : null}
          </Dashlet>
        </>
      ) : null}
    </div>
  );
}
