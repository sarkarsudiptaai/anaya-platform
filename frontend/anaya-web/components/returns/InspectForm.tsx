// Step 3 — inspect the goods: record the decision and account every line.
// A line is fully accounted for when restocked + disposed = returned.
'use client';

import { useState } from 'react';

import Dashlet from '@/components/ui/Dashlet';
import StatusPill from '@/components/ui/StatusPill';
import { recordInspectionAction } from './actions';
import {
  demoRecordInspection,
  demoUpdateLine,
} from './demo-return';
import { formatInr } from './format';
import type { ReturnDoc, SaleWithLines } from '@/lib/returns-api';

const RESULTS = [
  {
    value: 'RESTOCK',
    label: 'Restock — good goods, back on the shelf',
  },
  {
    value: 'REFURBISH',
    label: 'Refurbish — fix it first, then look again',
  },
  {
    value: 'DISPOSE',
    label: 'Dispose — write it off, it never sells again',
  },
] as const;

const CONDITIONS = [
  { value: 'GOOD', label: 'Good' },
  { value: 'DAMAGED', label: 'Damaged' },
  { value: 'EXPIRED', label: 'Expired' },
] as const;

const inputClass =
  'w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';

type Accounting = Record<
  string,
  { condition: string; qtyRestocked: number; qtyDisposed: number }
>;

function defaultAccounting(doc: ReturnDoc): Accounting {
  return Object.fromEntries(
    doc.lines.map((l) => [
      l.id,
      {
        condition: l.condition,
        qtyRestocked:
          l.qtyRestocked + l.qtyDisposed > 0
            ? l.qtyRestocked
            : l.condition === 'GOOD'
              ? l.qtyReturned
              : 0,
        qtyDisposed:
          l.qtyRestocked + l.qtyDisposed > 0
            ? l.qtyDisposed
            : l.condition === 'GOOD'
              ? 0
              : l.qtyReturned,
      },
    ]),
  );
}

export default function InspectForm({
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
  const [accounting, setAccounting] = useState<Accounting>(() =>
    defaultAccounting(doc),
  );
  const [result, setResult] = useState<string>('RESTOCK');
  const [remarks, setRemarks] = useState('');
  const [busy, setBusy] = useState(false);

  function setLine(
    lineId: string,
    patch: Partial<{ condition: string; qtyRestocked: number; qtyDisposed: number }>,
  ): void {
    setAccounting((prev) => ({
      ...prev,
      [lineId]: { ...prev[lineId], ...patch },
    }));
  }

  const allAccounted = doc.lines.every((l) => {
    const a = accounting[l.id];
    return (
      a !== undefined &&
      a.qtyRestocked + a.qtyDisposed === l.qtyReturned
    );
  });

  async function submit(): Promise<void> {
    setBusy(true);
    try {
      const entries = doc.lines.map((l) => ({
        lineId: l.id,
        condition: accounting[l.id]?.condition ?? l.condition,
        qtyRestocked: accounting[l.id]?.qtyRestocked ?? 0,
        qtyDisposed: accounting[l.id]?.qtyDisposed ?? 0,
      }));
      if (demo) {
        let current = doc;
        const recorded = demoRecordInspection(current, {
          result,
          remarks: remarks.trim() || null,
        });
        if (!recorded.ok) {
          onError(recorded.error);
          return;
        }
        current = recorded.doc;
        for (const entry of entries) {
          const updated = demoUpdateLine(current, entry.lineId, entry);
          if (!updated.ok) {
            onError(
              'The inspection was recorded, but one line could not be accounted for — ' +
                updated.error,
            );
            onDoc(current);
            return;
          }
          current = updated.doc;
        }
        onDoc(current);
        return;
      }
      const actionResult = await recordInspectionAction(doc.return.id, {
        result,
        remarks: remarks.trim() || null,
        accounting: entries,
      });
      if (!actionResult.ok || !actionResult.doc) {
        if (actionResult.doc) onDoc(actionResult.doc);
        onError(actionResult.error ?? 'The inspection could not be recorded.');
        return;
      }
      onDoc(actionResult.doc);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-4">
      <p className="text-sm text-slate-400">
        Look at each item. Good goods go back on the shelf, broken or used
        goods don&apos;t. Every line must be fully accounted for — what goes
        back plus what is written off must add up to what came back.
      </p>

      <div className="space-y-3">
        {doc.lines.map((line) => {
          const a = accounting[line.id] ?? {
            condition: line.condition,
            qtyRestocked: 0,
            qtyDisposed: 0,
          };
          const accounted =
            a.qtyRestocked + a.qtyDisposed === line.qtyReturned;
          const name =
            sale.skuNames[line.skuId] ?? `SKU ${line.skuId.slice(0, 8)}`;
          return (
            <div
              key={line.id}
              className="grid grid-cols-1 gap-2 rounded-lg border border-panel-border bg-panel px-4 py-3 sm:grid-cols-[1fr_150px_110px_110px] sm:items-end"
            >
              <div>
                <p className="font-semibold">{name}</p>
                <p className="text-sm text-slate-400">
                  {line.qtyReturned} came back · {line.condition}
                </p>
                <p
                  className={`text-sm ${accounted ? 'text-success-soft' : 'text-warning-soft'}`}
                >
                  {accounted
                    ? 'Fully accounted for'
                    : `${a.qtyRestocked + a.qtyDisposed} of ${line.qtyReturned} accounted for`}
                </p>
              </div>
              <label className="text-sm">
                <span className="mb-1 block text-slate-400">Condition</span>
                <select
                  value={a.condition}
                  onChange={(event) =>
                    setLine(line.id, { condition: event.target.value })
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
              <label className="text-sm">
                <span className="mb-1 block text-slate-400">
                  Back on shelf
                </span>
                <input
                  type="number"
                  min={0}
                  max={line.qtyReturned}
                  step={1}
                  value={a.qtyRestocked}
                  onChange={(event) =>
                    setLine(line.id, {
                      qtyRestocked: Math.max(
                        0,
                        Math.min(
                          line.qtyReturned,
                          Number(event.target.value) || 0,
                        ),
                      ),
                    })
                  }
                  className={inputClass}
                />
              </label>
              <label className="text-sm">
                <span className="mb-1 block text-slate-400">Write off</span>
                <input
                  type="number"
                  min={0}
                  max={line.qtyReturned}
                  step={1}
                  value={a.qtyDisposed}
                  onChange={(event) =>
                    setLine(line.id, {
                      qtyDisposed: Math.max(
                        0,
                        Math.min(
                          line.qtyReturned,
                          Number(event.target.value) || 0,
                        ),
                      ),
                    })
                  }
                  className={inputClass}
                />
              </label>
            </div>
          );
        })}
      </div>

      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        <label className="block text-sm">
          <span className="mb-1 block text-slate-400">Your decision</span>
          <select
            value={result}
            onChange={(event) => setResult(event.target.value)}
            className={inputClass}
          >
            {RESULTS.map((r) => (
              <option key={r.value} value={r.value}>
                {r.label}
              </option>
            ))}
          </select>
        </label>
        <label className="block text-sm">
          <span className="mb-1 block text-slate-400">
            Notes <span className="text-slate-500">(optional)</span>
          </span>
          <input
            value={remarks}
            onChange={(event) => setRemarks(event.target.value)}
            placeholder="Saleable, box torn…"
            className={inputClass}
          />
        </label>
      </div>

      {!allAccounted ? (
        <p className="text-sm text-warning-soft">
          Account for every line first — restocked plus written off must
          equal what came back.
        </p>
      ) : null}

      <button
        type="button"
        disabled={busy}
        onClick={() => void submit()}
        className="rounded-lg bg-blue-600 px-4 py-3 font-medium text-white hover:bg-blue-500 disabled:opacity-50"
      >
        {busy ? 'Recording…' : 'Record inspection'}
      </button>

      {doc.inspections.length > 0 ? (
        <Dashlet title="Inspections recorded">
          <div className="space-y-2 text-sm">
            {doc.inspections.map((inspection) => (
              <div
                key={inspection.id}
                className="flex items-center justify-between gap-3 border-b border-slate-800 py-2 last:border-0"
              >
                <span>
                  {inspection.result}
                  {inspection.remarks ? ` — ${inspection.remarks}` : ''}
                </span>
                <StatusPill tone="neutral">
                  {new Date(inspection.createdAt).toLocaleString('en-IN')}
                </StatusPill>
              </div>
            ))}
          </div>
        </Dashlet>
      ) : null}

      <p className="text-sm text-slate-400">
        Returned goods stay aside in quarantine until they are restocked or
        disposed of. Stock goes back up only after the goods are checked and
        found good — never on receipt alone. The refund value is capped by
        the goods coming back: {formatInr(
          doc.lines.reduce((sum, line) => {
            const saleLine = sale.lines.find(
              (l) => l.skuId === line.skuId,
            );
            return sum + (saleLine ? saleLine.unitPrice * line.qtyReturned : 0);
          }, 0),
        )}{' '}
        at the prices charged on the bill.
      </p>
    </div>
  );
}
