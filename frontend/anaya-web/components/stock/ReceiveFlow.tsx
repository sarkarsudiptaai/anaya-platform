// Receive stock — day step 4 (route /app/stock/receive). Wording follows
// anaya-user-journey-clean/day/receive-stock.html: "The supplier's van is
// here. Count everything before you sign."
//
// The flow follows the backend exactly: pick an open (SENT) purchase
// order → count per line (received, accepted, optional batch) → create the
// GRN and send it for checking → QC each line (a failed line rejects
// everything on it) → post the receipt. Only posting moves the stock:
// the accepted quantities go into the store and a ledger row is written
// per line. Over-receipt is refused by the API and its 400 is shown
// honestly — nothing is saved on a refused post.
'use client';

import { useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';

import Dashlet from '@/components/ui/Dashlet';
import EmptyState from '@/components/ui/EmptyState';
import StatusPill from '@/components/ui/StatusPill';
import type { Batch } from '@/lib/inventory-api';
import type {
  GoodsReceipt,
  PurchaseOrder,
  PurchaseOrderLine,
} from '@/lib/procurement-api';
import { isQcDecided, isQcPassed } from '@/lib/qc-status';
import {
  cancelPoAction,
  closePoAction,
  createGrnAction,
  postGrnAction,
  recordQcAction,
  rejectGrnAction,
  submitForQcAction,
  type StockMode,
} from './actions';

export type ReceiveLineView = {
  poLine: PurchaseOrderLine;
  skuName: string;
  skuCode: string;
  batches: Batch[];
};

export type ReceivePoView = {
  po: PurchaseOrder;
  supplierName: string;
  storeName: string;
  lines: ReceiveLineView[];
};

export type OpenPoRow = {
  po: PurchaseOrder;
  supplierName: string;
  storeName: string;
  ordered: number;
  received: number;
};

export type PendingGrnView = {
  grn: GoodsReceipt;
  poNumber: string;
  lineNames: Record<string, string>;
};

export type ReceiveFlowProps = {
  mode: StockMode;
  openPOs: OpenPoRow[];
  selected: ReceivePoView | null;
  defaultGrnNumber: string;
  receivedDate: string;
  pendingGrns?: PendingGrnView[];
  closablePOs?: OpenPoRow[];
  canWrite?: boolean;
};

type LineForm = {
  received: string;
  accepted: string;
  batchId: string;
};

function fmtQty(qty: number): string {
  return Number.isInteger(qty) ? String(qty) : qty.toFixed(2);
}

function fmtMoney(amount: number): string {
  return `₹${amount.toLocaleString('en-IN')}`;
}

export default function ReceiveFlow({
  mode,
  openPOs,
  selected,
  defaultGrnNumber,
  receivedDate,
  pendingGrns = [],
  closablePOs = [],
  canWrite = true,
}: ReceiveFlowProps) {
  const [grnNumber, setGrnNumber] = useState(defaultGrnNumber);
  const [lines, setLines] = useState<Record<string, LineForm>>(() => {
    const initial: Record<string, LineForm> = {};
    for (const view of selected?.lines ?? []) {
      const remaining = view.poLine.qtyOrdered - view.poLine.qtyReceived;
      initial[view.poLine.id] = {
        received: String(remaining),
        accepted: String(remaining),
        batchId: '',
      };
    }
    return initial;
  });
  const [grn, setGrn] = useState<GoodsReceipt | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const router = useRouter();

  const selectedPo = selected?.po ?? null;
  const allDecided =
    grn !== null &&
    grn.lines.length > 0 &&
    grn.lines.every((l) => isQcDecided(l.qcStatus));

  function lineView(poLineId: string): ReceiveLineView | undefined {
    return selected?.lines.find((v) => v.poLine.id === poLineId);
  }

  function setLine(poLineId: string, patch: Partial<LineForm>) {
    setLines((prev) => ({
      ...prev,
      [poLineId]: { ...(prev[poLineId] ?? { received: '0', accepted: '0', batchId: '' }), ...patch },
    }));
  }

  async function run(
    work: () => Promise<{ ok: boolean; grn: GoodsReceipt | null; error?: string }>,
  ) {
    setBusy(true);
    setError(null);
    try {
      const result = await work();
      if (result.grn !== null) setGrn(result.grn);
      if (!result.ok) setError(result.error ?? 'Something went wrong.');
    } catch {
      setError('Could not reach the Anaya services.');
    } finally {
      setBusy(false);
    }
  }

  async function submitGrn() {
    if (selectedPo === null) return;
    const formLines = (selected?.lines ?? []).map((view) => {
      const form = lines[view.poLine.id] ?? { received: '0', accepted: '0', batchId: '' };
      const remaining = view.poLine.qtyOrdered - view.poLine.qtyReceived;
      const received = Number(form.received);
      const accepted = Number(form.accepted);
      return { view, received, accepted, remaining };
    });
    for (const { view, received, accepted, remaining } of formLines) {
      if (!Number.isFinite(received) || !Number.isFinite(accepted)) {
        setError(`Enter numbers for ${view.skuName}.`);
        return;
      }
      if (received < 0 || accepted < 0) {
        setError(`Quantities for ${view.skuName} cannot be below zero.`);
        return;
      }
      if (received > remaining) {
        setError(
          `${view.skuName}: you counted ${fmtQty(received)} but only ${fmtQty(remaining)} are still owed on this order — over-receipt is not allowed.`,
        );
        return;
      }
      if (accepted > received) {
        setError(`${view.skuName}: accepted cannot be more than received.`);
        return;
      }
    }
    const counted = formLines.filter((f) => f.received > 0);
    if (counted.length === 0) {
      setError('Receive at least one item — every line is zero.');
      return;
    }
    await run(() =>
      createGrnAction(mode, {
        grnNumber,
        poId: selectedPo.id,
        storeId: selectedPo.storeId,
        receivedDate,
        lines: counted.map((f) => ({
          poLineId: f.view.poLine.id,
          skuId: f.view.poLine.skuId,
          qtyReceived: f.received,
          qtyAccepted: f.accepted,
          batchId: lines[f.view.poLine.id]?.batchId || null,
        })),
      }),
    );
  }

  return (
    <div className="space-y-4">
      {error !== null && (
        <div
          role="alert"
          className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200"
        >
          {error}
        </div>
      )}

      {notice !== null && (
        <div role="status" className="rounded-lg border border-emerald-900 bg-emerald-950/60 px-4 py-3 text-sm text-emerald-200">{notice}</div>
      )}
      {grn !== null && grn.status === 'REJECTED' ? (
        <Dashlet title={`Receipt ${grn.grnNumber} rejected`} pill={{ label: 'REJECTED', tone: 'red' }}>
          <p className="text-sm">The whole receipt was refused — no stock moved. The order stays open for a fresh receipt.</p>
          <p className="mt-3"><Link href="/app/stock/receive" className="rounded-lg border border-accent px-4 py-2 text-sm font-medium text-accent-soft no-underline">Back to open orders</Link></p>
        </Dashlet>
      ) : null}
      {grn !== null && grn.status === 'POSTED' ? (
        <Dashlet title={`Receipt ${grn.grnNumber} posted`} pill={{ label: 'POSTED', tone: 'green' }}>
          <p className="text-sm">
            Stock is up. The accepted quantities were added to{' '}
            {selected?.storeName ?? 'the store'} and a ledger row was written
            for each line. Short or broken goods were written down on the
            receipt — they are not paid for until that is settled with the
            supplier.
          </p>
          <p className="mt-3 flex flex-wrap gap-2">
            <Link
              href="/app/stock/check"
              className="rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white no-underline hover:bg-blue-500"
            >
              Check the stock now
            </Link>
            <Link
              href="/app/stock/receive"
              className="rounded-lg border border-accent px-4 py-2 text-sm font-medium text-accent-soft no-underline"
            >
              Receive another order
            </Link>
          </p>
        </Dashlet>
      ) : null}

      {pendingGrns.length > 0 && grn === null ? (
        <Dashlet title="Receipts waiting for checking" pill={{ label: `${pendingGrns.length} waiting`, tone: 'amber' }}>
          <ul className="divide-y divide-slate-800 text-sm">
            {pendingGrns.map((v) => (
              <li key={v.grn.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <div>
                  <span className="font-semibold text-white">{v.grn.grnNumber}</span>
                  <span className="ml-2 text-slate-400">{v.poNumber} · {v.grn.receivedDate}</span>
                  <span className="ml-2"><StatusPill tone="amber">{v.grn.status}</StatusPill></span>
                </div>
                <span className="flex gap-2">
                {mode === 'live' ? (
                  <button type="button" disabled={busy || !canWrite}
                    onClick={() => { if (window.confirm(`Reject receipt ${v.grn.grnNumber} entirely? No stock will move.`)) void run(() => rejectGrnAction(mode, v.grn.id)); }}
                    className="rounded-lg border border-red-900 px-4 py-2 text-sm text-red-300 hover:bg-red-950 disabled:opacity-50">
                    Reject
                  </button>
                ) : null}
                <button type="button" disabled={!canWrite}
                  onClick={() => { setGrn(v.grn); setError(null); }}
                  className="rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-500 disabled:opacity-50">
                  {v.grn.status === 'DRAFT' ? 'Resume — send for checking' : 'Resume checking'}
                </button>
                </span>
              </li>
            ))}
          </ul>
          {!canWrite ? <p className="mt-2 text-sm text-warning-soft">You need procurement.write permission to check or post receipts.</p> : null}
        </Dashlet>
      ) : null}

      <Dashlet
        title="Open purchase orders"
        pill={{ label: `${openPOs.length} open`, tone: 'neutral' }}
      >
        {openPOs.length === 0 ? (
          <EmptyState
            title="No open purchase orders"
            description="Nothing is on its way. An order shows here once it is approved and sent to the supplier."
          />
        ) : (
          <ul className="divide-y divide-slate-800 text-sm">
            {openPOs.map((row) => {
              const isSelected = selectedPo?.id === row.po.id;
              return (
                <li key={row.po.id} className="py-2">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <div>
                      <Link
                        href={`/app/stock/receive?po=${row.po.id}`}
                        className="font-semibold text-white no-underline hover:underline"
                      >
                        {row.po.poNumber}
                      </Link>
                      <span className="ml-2 text-slate-400">
                        {row.supplierName} · {row.storeName}
                      </span>
                      <span className="ml-2 text-slate-400">
                        due {row.po.expectedDate ?? '—'}
                      </span>
                    </div>
                    <div className="flex items-center gap-2">
                      <span className="text-slate-400">
                        received {fmtQty(row.received)} of {fmtQty(row.ordered)}
                      </span>
                      <StatusPill tone="blue">{row.po.status}</StatusPill>
                      {isSelected ? (
                        <StatusPill tone="green">Receiving</StatusPill>
                      ) : null}
                      {mode === 'live' && canWrite && row.po.status === 'SENT' && !pendingGrns.some((v) => v.grn.poId === row.po.id) ? (
                        <button type="button" disabled={busy}
                          onClick={() => {
                            if (!window.confirm(`Cancel ${row.po.poNumber} (${fmtMoney(row.po.totalAmount)})? It will be marked CANCELLED, not deleted.`)) return;
                            setBusy(true); setError(null);
                            cancelPoAction(row.po.id).then((r) => {
                              if (!r.ok) setError(r.error ?? 'Cancel failed.');
                              else { setNotice(`${row.po.poNumber} cancelled.`); router.refresh(); }
                            }).catch(() => setError('Could not reach the Anaya services.')).finally(() => setBusy(false));
                          }}
                          className="rounded-md border border-red-900 px-3 py-1 text-xs text-red-300 hover:bg-red-950 disabled:opacity-50">
                          Cancel PO
                        </button>
                      ) : null}
                    </div>
                  </div>
                  <p className="mt-1 text-slate-400">
                    Total {fmtMoney(row.po.totalAmount)}
                    {mode === 'demo' ? ' · Demo — not a real order' : ''}
                  </p>
                </li>
              );
            })}
          </ul>
        )}
      </Dashlet>

      {mode === 'live' && closablePOs.length > 0 ? (
        <Dashlet title="Received orders — ready to close" pill={{ label: `${closablePOs.length} received`, tone: 'green' }}>
          <ul className="divide-y divide-slate-800 text-sm">
            {closablePOs.map((row) => (
              <li key={row.po.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <span><span className="font-semibold text-white">{row.po.poNumber}</span>
                  <span className="ml-2 text-slate-400">{row.supplierName} · {row.storeName} · {fmtMoney(row.po.totalAmount)}</span>
                  <span className="ml-2"><StatusPill tone="green">{row.po.status}</StatusPill></span></span>
                <button type="button" disabled={busy || !canWrite}
                  onClick={() => {
                    if (!window.confirm(`Close ${row.po.poNumber}? A closed order cannot be received against again.`)) return;
                    setBusy(true); setError(null);
                    closePoAction(row.po.id).then((r) => {
                      if (!r.ok) setError(r.error ?? 'Close failed.');
                      else { setNotice(`${row.po.poNumber} closed.`); router.refresh(); }
                    }).catch(() => setError('Could not reach the Anaya services.')).finally(() => setBusy(false));
                  }}
                  className="rounded-md border border-accent px-3 py-1 text-xs font-medium text-accent-soft disabled:opacity-50">
                  Close PO
                </button>
              </li>
            ))}
          </ul>
          {!canWrite ? <p className="mt-2 text-sm text-warning-soft">You need procurement.write permission to close orders.</p> : null}
        </Dashlet>
      ) : null}

      {selected !== null && grn === null ? (
        <Dashlet title={`Receive ${selected.po.poNumber}`}>
          <p className="text-sm text-slate-400">
            Count everything before you sign. Short or broken goods are
            written down and told to the supplier.
          </p>
          <div className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-2">
            <label className="block text-sm">
              <span className="mb-1 block text-slate-400">Receipt number</span>
              <input
                value={grnNumber}
                onChange={(e) => setGrnNumber(e.target.value)}
                className="w-full rounded-md border border-panel-border bg-[#0b1220] px-3 py-2 text-sm text-white"
              />
            </label>
            <div className="block text-sm">
              <span className="mb-1 block text-slate-400">Received on</span>
              <p className="mt-2 font-medium text-white">{receivedDate}</p>
            </div>
          </div>
          <table className="mt-3 w-full text-sm">
            <thead>
              <tr className="text-left text-slate-400">
                <th className="py-2 pr-2 font-medium">Goods</th>
                <th className="py-2 pr-2 font-medium">Ordered</th>
                <th className="py-2 pr-2 font-medium">Already in</th>
                <th className="py-2 pr-2 font-medium">Arrived</th>
                <th className="py-2 pr-2 font-medium">Accepted</th>
                <th className="py-2 font-medium">Batch</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-800">
              {selected.lines.map((view) => {
                const form = lines[view.poLine.id] ?? { received: '0', accepted: '0', batchId: '' };
                const remaining = view.poLine.qtyOrdered - view.poLine.qtyReceived;
                return (
                  <tr key={view.poLine.id} className="align-top">
                    <td className="py-2 pr-2">
                      <span className="font-medium text-white">{view.skuName}</span>
                      <span className="block text-xs text-slate-500">{view.skuCode}</span>
                    </td>
                    <td className="py-2 pr-2">{fmtQty(view.poLine.qtyOrdered)}</td>
                    <td className="py-2 pr-2">{fmtQty(view.poLine.qtyReceived)}</td>
                    <td className="py-2 pr-2">
                      <input
                        type="number"
                        min={0}
                        max={remaining}
                        step="any"
                        value={form.received}
                        onChange={(e) => setLine(view.poLine.id, { received: e.target.value })}
                        aria-label={`Arrived quantity for ${view.skuName}`}
                        className="w-20 rounded-md border border-panel-border bg-[#0b1220] px-2 py-1 text-sm text-white"
                      />
                      <span className="ml-1 text-xs text-slate-500">of {fmtQty(remaining)} owed</span>
                    </td>
                    <td className="py-2 pr-2">
                      <input
                        type="number"
                        min={0}
                        step="any"
                        value={form.accepted}
                        onChange={(e) => setLine(view.poLine.id, { accepted: e.target.value })}
                        aria-label={`Accepted quantity for ${view.skuName}`}
                        className="w-20 rounded-md border border-panel-border bg-[#0b1220] px-2 py-1 text-sm text-white"
                      />
                    </td>
                    <td className="py-2">
                      {view.batches.length === 0 ? (
                        <span className="text-xs text-slate-500">No batch</span>
                      ) : (
                        <select
                          value={form.batchId}
                          onChange={(e) => setLine(view.poLine.id, { batchId: e.target.value })}
                          aria-label={`Batch for ${view.skuName}`}
                          className="rounded-md border border-panel-border bg-[#0b1220] px-2 py-1 text-sm text-white"
                        >
                          <option value="">No batch</option>
                          {view.batches.map((b) => (
                            <option key={b.id} value={b.id}>
                              {b.batchCode}
                            </option>
                          ))}
                        </select>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
          <p className="mt-2 text-sm text-slate-400">
            Accepted is what goes into stock. Anything received but not
            accepted is written down as rejected on the receipt.
          </p>
          <div className="mt-3">
            <button
              type="button"
              onClick={submitGrn}
              disabled={busy}
              className="rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
            >
              {busy ? 'Saving…' : 'Save receipt and send for checking'}
            </button>
          </div>
        </Dashlet>
      ) : null}

      {grn !== null && grn.status === 'DRAFT' ? (
        <Dashlet title={`Receipt ${grn.grnNumber}`} pill={{ label: 'DRAFT', tone: 'neutral' }}>
          <p className="text-sm">
            The receipt was saved but could not be sent for checking. Send it
            now, or leave it — it stays a draft until it is checked.
          </p>
          <div className="mt-3">
            <button
              type="button"
              onClick={() => run(() => submitForQcAction(mode, grn.id))}
              disabled={busy}
              className="rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
            >
              {busy ? 'Sending…' : 'Send for checking'}
            </button>
            {mode === 'live' ? (
              <button type="button" disabled={busy || !canWrite}
                onClick={() => { if (window.confirm(`Reject receipt ${grn.grnNumber} entirely? No stock will move.`)) void run(() => rejectGrnAction(mode, grn.id)); }}
                className="ml-2 rounded-lg border border-red-900 px-4 py-2 font-medium text-red-300 hover:bg-red-950 disabled:opacity-50">
                Reject receipt
              </button>
            ) : null}
          </div>
        </Dashlet>
      ) : null}

      {grn !== null && grn.status === 'QC_PENDING' ? (
        <Dashlet title={`Check ${grn.grnNumber}`} pill={{ label: 'QC_PENDING', tone: 'amber' }}>
          <p className="text-sm text-slate-400">
            Check each line. Passing a line accepts what was counted; failing
            a line rejects everything received on it — it goes back to the
            supplier, not into stock.
          </p>
          <ul className="mt-2 divide-y divide-slate-800 text-sm">
            {grn.lines.map((line) => {
              const view = lineView(line.poLineId);
              const decided = isQcDecided(line.qcStatus);
              return (
                <li key={line.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                  <div>
                    <span className="font-medium text-white">
                      {view?.skuName ?? pendingGrns.find((v) => v.grn.id === grn.id)?.lineNames[line.id] ?? 'Goods'}
                    </span>
                    <span className="ml-2 text-slate-400">
                      received {fmtQty(line.qtyReceived)} · accepted {fmtQty(line.qtyAccepted)}
                      {line.qtyRejected > 0 ? ` · rejected ${fmtQty(line.qtyRejected)}` : ''}
                    </span>
                  </div>
                  <div className="flex items-center gap-2">
                    {decided ? (
                      <StatusPill tone={isQcPassed(line.qcStatus) ? 'green' : 'red'}>
                        {isQcPassed(line.qcStatus) ? 'Passed' : 'Failed'}
                      </StatusPill>
                    ) : (
                      <>
                        <button
                          type="button"
                          onClick={() => run(() => recordQcAction(mode, grn.id, line.id, true))}
                          disabled={busy || !canWrite}
                          className="rounded-md border border-accent px-3 py-1 text-xs font-medium text-accent-soft disabled:opacity-50"
                        >
                          Pass
                        </button>
                        <button
                          type="button"
                          onClick={() => run(() => recordQcAction(mode, grn.id, line.id, false))}
                          disabled={busy || !canWrite}
                          className="rounded-md border border-red-900 px-3 py-1 text-xs text-red-300 hover:bg-red-950 disabled:opacity-50"
                        >
                          Fail
                        </button>
                      </>
                    )}
                  </div>
                </li>
              );
            })}
          </ul>
          <div className="mt-3">
            <button
              type="button"
              onClick={() => run(() => postGrnAction(mode, grn.id))}
              disabled={busy || !allDecided || !canWrite}
              className="rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
            >
              {busy ? 'Posting…' : 'Post receipt — stock goes up'}
            </button>
            {mode === 'live' ? (
              <button type="button" disabled={busy || !canWrite}
                onClick={() => { if (window.confirm(`Reject receipt ${grn.grnNumber} entirely? No stock will move.`)) void run(() => rejectGrnAction(mode, grn.id)); }}
                className="ml-2 rounded-lg border border-red-900 px-4 py-2 font-medium text-red-300 hover:bg-red-950 disabled:opacity-50">
                Reject receipt
              </button>
            ) : null}
            {!allDecided ? (
              <p className="mt-2 text-sm text-warning-soft">
                Every line needs a pass or fail before the receipt can be posted.
              </p>
            ) : null}
          </div>
        </Dashlet>
      ) : null}
    </div>
  );
}
