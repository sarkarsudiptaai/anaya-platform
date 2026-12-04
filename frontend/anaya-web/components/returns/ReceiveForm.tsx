// Step 2 — receive the return with its lines, then manage the lines while
// the return is still RECEIVED. Live calls go through the Server Actions;
// in demo mode the same steps run against the in-memory demo return.
'use client';

import { useState } from 'react';

import Dashlet from '@/components/ui/Dashlet';
import {
  addReturnLineAction,
  createReturnAction,
  removeReturnLineAction,
  searchSkusAction,
  startInspectionAction,
} from './actions';
import {
  demoAddLine,
  demoCreateReturn,
  demoRemoveLine,
  demoStartInspection,
} from './demo-return';
import { formatInr } from './format';
import type { ReturnDoc, SaleWithLines } from '@/lib/returns-api';

const REASONS = [
  { value: 'DAMAGED', label: 'Damaged — broken or torn' },
  { value: 'WRONG_ITEM', label: 'Wrong item — not what they wanted' },
  { value: 'CHANGED_MIND', label: 'Changed mind' },
  { value: 'DEFECTIVE', label: 'Defective — does not work' },
  { value: 'OTHER', label: 'Other reason' },
] as const;

const CONDITIONS = [
  { value: 'GOOD', label: 'Good — saleable as it is' },
  { value: 'DAMAGED', label: 'Damaged' },
  { value: 'EXPIRED', label: 'Expired' },
] as const;

const inputClass =
  'w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';

function saleLineName(sale: SaleWithLines, skuId: string): string {
  return sale.skuNames[skuId] ?? `SKU ${skuId.slice(0, 8)}`;
}

export default function ReceiveForm({
  sale,
  demo,
  doc,
  onDoc,
  onError,
}: {
  sale: SaleWithLines;
  demo: boolean;
  doc: ReturnDoc | null;
  onDoc: (doc: ReturnDoc) => void;
  onError: (message: string) => void;
}) {
  const [quantities, setQuantities] = useState<Record<string, number>>(() =>
    Object.fromEntries(sale.lines.map((l) => [l.id, l.qty])),
  );
  const [conditions, setConditions] = useState<Record<string, string>>(() =>
    Object.fromEntries(sale.lines.map((l) => [l.id, 'GOOD'])),
  );
  const [reason, setReason] = useState<string>('DAMAGED');
  const [busy, setBusy] = useState(false);

  // Add-a-line row (only while RECEIVED).
  const [search, setSearch] = useState('');
  const [searchResults, setSearchResults] = useState<
    { id: string; name: string; skuCode: string }[]
  >([]);
  const [pickedSku, setPickedSku] = useState<{
    id: string;
    name: string;
  } | null>(null);
  const [addQty, setAddQty] = useState(1);
  const [addCondition, setAddCondition] = useState('GOOD');

  async function receive(): Promise<void> {
    setBusy(true);
    try {
      const lines = sale.lines
        .map((l) => ({
          skuId: l.skuId,
          qtyReturned: quantities[l.id] ?? 0,
          condition: conditions[l.id] ?? 'GOOD',
        }))
        .filter((l) => l.qtyReturned > 0);
      if (lines.length === 0) {
        onError('Choose at least one item to return, with a quantity above zero.');
        return;
      }
      if (demo) {
        const result = demoCreateReturn(sale, { reasonCode: reason, lines });
        if (!result.ok) {
          onError(result.error);
          return;
        }
        onDoc(result.doc);
        return;
      }
      const result = await createReturnAction({
        saleId: sale.sale.id,
        reasonCode: reason,
        lines,
      });
      if (!result.ok || !result.doc) {
        onError(result.error ?? 'The return could not be received.');
        return;
      }
      onDoc(result.doc);
    } finally {
      setBusy(false);
    }
  }

  async function startInspection(): Promise<void> {
    if (!doc) return;
    setBusy(true);
    try {
      if (demo) {
        const result = demoStartInspection(doc);
        if (!result.ok) {
          onError(result.error);
          return;
        }
        onDoc(result.doc);
        return;
      }
      const result = await startInspectionAction(doc.return.id);
      if (!result.ok || !result.doc) {
        onError(result.error ?? 'Inspection could not be started.');
        return;
      }
      onDoc(result.doc);
    } finally {
      setBusy(false);
    }
  }

  async function removeLine(lineId: string): Promise<void> {
    if (!doc) return;
    setBusy(true);
    try {
      if (demo) {
        const result = demoRemoveLine(doc, lineId);
        if (!result.ok) {
          onError(result.error);
          return;
        }
        onDoc(result.doc);
        return;
      }
      const result = await removeReturnLineAction(doc.return.id, lineId);
      if (!result.ok || !result.doc) {
        onError(result.error ?? 'That line could not be removed.');
        return;
      }
      onDoc(result.doc);
    } finally {
      setBusy(false);
    }
  }

  async function searchGoods(): Promise<void> {
    const result = await searchSkusAction(search);
    if (!result.ok || !result.skus) {
      onError(result.error ?? 'Could not search the goods.');
      return;
    }
    setSearchResults(result.skus);
  }

  async function addLine(): Promise<void> {
    if (!doc || !pickedSku) return;
    setBusy(true);
    try {
      if (demo) {
        const result = demoAddLine(doc, sale, {
          skuId: pickedSku.id,
          qtyReturned: addQty,
          condition: addCondition,
        });
        if (!result.ok) {
          onError(result.error);
          return;
        }
        onDoc(result.doc);
        setPickedSku(null);
        return;
      }
      const result = await addReturnLineAction(doc.return.id, {
        skuId: pickedSku.id,
        qtyReturned: addQty,
        condition: addCondition,
      });
      if (!result.ok || !result.doc) {
        onError(result.error ?? 'That line could not be added.');
        return;
      }
      onDoc(result.doc);
      setPickedSku(null);
    } finally {
      setBusy(false);
    }
  }

  const billTotal = sale.lines.reduce((sum, l) => sum + l.lineTotal, 0);

  return (
    <div className="space-y-4">
      <Dashlet
        title={`Bill ${sale.sale.invoiceNumber}`}
        pill={{ label: sale.sale.status, tone: 'blue' }}
      >
        <div className="space-y-2 text-sm">
          {sale.lines.map((line) => (
            <div
              key={line.id}
              className="flex items-center justify-between gap-3 border-b border-slate-800 py-2 last:border-0"
            >
              <span>
                {saleLineName(sale, line.skuId)} · {line.qty} ×{' '}
                {formatInr(line.unitPrice)}
              </span>
              <span className="font-semibold">{formatInr(line.lineTotal)}</span>
            </div>
          ))}
          <div className="flex items-center justify-between gap-3 pt-1">
            <span className="text-slate-400">Bill total</span>
            <span className="font-semibold">{formatInr(billTotal)}</span>
          </div>
          {sale.payments.length > 0 ? (
            <p className="text-slate-400">
              Paid{' '}
              {sale.payments
                .map((p) => `${formatInr(p.amount)} by ${p.method}`)
                .join(', ')}{' '}
              — a refund goes back the same way.
            </p>
          ) : null}
        </div>
      </Dashlet>

      {!doc ? (
        <>
          <p className="text-sm text-slate-400">
            Tick what is coming back, and how much of it. The goods stay
            aside until they are checked — nothing goes back on the shelf
            yet.
          </p>
          <div className="space-y-3">
            {sale.lines.map((line) => (
              <div
                key={line.id}
                className="grid grid-cols-1 gap-2 rounded-lg border border-panel-border bg-panel px-4 py-3 sm:grid-cols-[1fr_110px_220px] sm:items-end"
              >
                <div>
                  <p className="font-semibold">
                    {saleLineName(sale, line.skuId)}
                  </p>
                  <p className="text-sm text-slate-400">
                    Bought {line.qty} × {formatInr(line.unitPrice)}
                  </p>
                </div>
                <label className="text-sm">
                  <span className="mb-1 block text-slate-400">
                    Qty coming back
                  </span>
                  <input
                    type="number"
                    min={0}
                    max={line.qty}
                    step={1}
                    value={quantities[line.id] ?? 0}
                    onChange={(event) =>
                      setQuantities((prev) => ({
                        ...prev,
                        [line.id]: Math.max(
                          0,
                          Math.min(line.qty, Number(event.target.value) || 0),
                        ),
                      }))
                    }
                    className={inputClass}
                  />
                </label>
                <label className="text-sm">
                  <span className="mb-1 block text-slate-400">
                    How it looks
                  </span>
                  <select
                    value={conditions[line.id] ?? 'GOOD'}
                    onChange={(event) =>
                      setConditions((prev) => ({
                        ...prev,
                        [line.id]: event.target.value,
                      }))
                    }
                    className={inputClass}
                  >
                    {CONDITIONS.map((c) => (
                      <option key={c.value} value={c.value}>
                        {c.label}
                      </option>
                    ))}
                  </select>
                </label>
              </div>
            ))}
          </div>
          <label className="block max-w-xl text-sm">
            <span className="mb-1 block text-slate-400">
              Why is it coming back?
            </span>
            <select
              value={reason}
              onChange={(event) => setReason(event.target.value)}
              className={inputClass}
            >
              {REASONS.map((r) => (
                <option key={r.value} value={r.value}>
                  {r.label}
                </option>
              ))}
            </select>
          </label>
          <button
            type="button"
            disabled={busy}
            onClick={() => void receive()}
            className="rounded-lg bg-blue-600 px-4 py-3 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
          >
            {busy ? 'Receiving…' : 'Receive the return'}
          </button>
        </>
      ) : (
        <>
          <Dashlet
            title={`Return ${doc.return.returnNumber}`}
            pill={{
              label: doc.return.status,
              tone: doc.return.status === 'RECEIVED' ? 'amber' : 'blue',
            }}
          >
            <div className="space-y-2 text-sm">
              {doc.lines.map((line) => (
                <div
                  key={line.id}
                  className="flex items-center justify-between gap-3 border-b border-slate-800 py-2 last:border-0"
                >
                  <span>
                    {saleLineName(sale, line.skuId)} · {line.qtyReturned}{' '}
                    coming back · {line.condition}
                  </span>
                  <button
                    type="button"
                    disabled={busy}
                    onClick={() => void removeLine(line.id)}
                    className="rounded-md border border-panel-border px-2 py-1 text-xs text-slate-300 hover:border-danger hover:text-danger-soft disabled:opacity-50"
                  >
                    Remove
                  </button>
                </div>
              ))}
              <p className="text-slate-400">
                Returned goods stay aside in quarantine until they are
                restocked or disposed of — stock does not go back on the
                shelf on receipt alone.
              </p>
            </div>
          </Dashlet>

          {!demo ? (
            <div className="rounded-lg border border-panel-border bg-panel px-4 py-3">
              <p className="text-sm font-semibold">Add another item</p>
              <div className="mt-2 flex max-w-xl gap-2">
                <input
                  value={search}
                  onChange={(event) => setSearch(event.target.value)}
                  placeholder="Search goods by name…"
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
                        onClick={() => setPickedSku({ id: s.id, name: s.name })}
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
              {pickedSku ? (
                <div className="mt-3 flex max-w-xl flex-wrap items-end gap-2">
                  <label className="text-sm">
                    <span className="mb-1 block text-slate-400">Qty</span>
                    <input
                      type="number"
                      min={1}
                      step={1}
                      value={addQty}
                      onChange={(event) =>
                        setAddQty(Math.max(1, Number(event.target.value) || 1))
                      }
                      className={`${inputClass} w-24`}
                    />
                  </label>
                  <label className="text-sm">
                    <span className="mb-1 block text-slate-400">
                      How it looks
                    </span>
                    <select
                      value={addCondition}
                      onChange={(event) => setAddCondition(event.target.value)}
                      className={inputClass}
                    >
                      {CONDITIONS.map((c) => (
                        <option key={c.value} value={c.value}>
                          {c.label}
                        </option>
                      ))}
                    </select>
                  </label>
                  <button
                    type="button"
                    disabled={busy}
                    onClick={() => void addLine()}
                    className="rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
                  >
                    Add {pickedSku.name}
                  </button>
                </div>
              ) : null}
            </div>
          ) : null}

          <button
            type="button"
            disabled={busy}
            onClick={() => void startInspection()}
            className="rounded-lg bg-blue-600 px-4 py-3 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
          >
            {busy ? 'Starting…' : 'Start inspection — look at the goods'}
          </button>
        </>
      )}
    </div>
  );
}
