// Handle a return — the day's third job. The steps follow the Returns
// rules: find the bill, receive the goods with their lines, inspect them,
// take exactly one outcome, close. Live steps call the Server Actions;
// when the backend is unreachable the same steps run in memory against
// the demo bill — and are marked as demo throughout.
'use client';

import { useState } from 'react';
import Link from 'next/link';

import Dashlet from '@/components/ui/Dashlet';
import StatusPill from '@/components/ui/StatusPill';
import BillLookup from './BillLookup';
import InspectForm from './InspectForm';
import OutcomePanel from './OutcomePanel';
import ReceiveForm from './ReceiveForm';
import { formatInr } from './format';
import type { OpenReturn, ReturnDoc, ReturnItem, SaleWithLines } from '@/lib/returns-api';
import { cancelReturnAction } from './actions';

const STEPS = ['Find the bill', 'Receive the goods', 'Inspect', 'Outcome'];

export function DemoBadge() {
  return (
    <div
      role="status"
      className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300"
    >
      Demo data — backend unreachable
    </div>
  );
}

function stepIndex(
  sale: SaleWithLines | null,
  doc: ReturnDoc | null,
): number {
  if (!sale) return 0;
  if (!doc) return 1;
  if (doc.return.status === 'RECEIVED') return 1;
  if (doc.return.status === 'UNDER_INSPECTION') {
    return doc.inspections.length === 0 ? 2 : 3;
  }
  if (doc.return.status === 'CLOSED') return 4;
  return 3;
}

export default function ReturnFlow({
  backendReachable,
  openReturns = [],
  history = [],
}: {
  backendReachable: boolean;
  openReturns?: OpenReturn[];
  history?: ReturnItem[];
}) {
  const [sale, setSale] = useState<SaleWithLines | null>(null);
  const [demo, setDemo] = useState(false);
  const [doc, setDoc] = useState<ReturnDoc | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [inspectAgain, setInspectAgain] = useState(false);

  const step = stepIndex(sale, doc);
  const isOutcome =
    doc !== null &&
    ['RESTOCKED', 'EXCHANGED', 'REFUNDED', 'DISPOSED'].includes(
      doc.return.status,
    );

  function found(nextSale: SaleWithLines, isDemo: boolean): void {
    setSale(nextSale);
    setDemo(isDemo);
    setDoc(null);
    setError(null);
    setInspectAgain(false);
  }

  function changed(nextDoc: ReturnDoc): void {
    setDoc(nextDoc);
    setError(null);
    setInspectAgain(false);
  }

  function failed(message: string): void {
    setError(message);
  }

  function startOver(): void {
    setSale(null);
    setDemo(false);
    setDoc(null);
    setError(null);
    setInspectAgain(false);
  }

  return (
    <div>
      {(demo || !backendReachable) && step > 0 ? <DemoBadge /> : null}
      {demo && doc ? (
        <p className="mb-4">
          <StatusPill tone="amber">Demo — not a real return</StatusPill>
        </p>
      ) : null}

      <ol className="mb-6 flex flex-wrap gap-2 text-sm">
        {STEPS.map((label, index) => (
          <li
            key={label}
            className={`rounded-full border px-3 py-1 ${
              index < step
                ? 'border-success/40 bg-success/15 text-success-soft'
                : index === step
                  ? 'border-accent bg-accent/10 font-semibold text-accent-soft'
                  : 'border-panel-border text-muted'
            }`}
          >
            {index + 1}. {label}
          </li>
        ))}
      </ol>

      {error ? (
        <p
          role="alert"
          className="mb-4 rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200"
        >
          {error}
        </p>
      ) : null}

      {step === 0 && openReturns.length > 0 ? (
        <Dashlet title="Returns waiting" pill={{ label: `${openReturns.length} open`, tone: 'amber' }}>
          <ul className="divide-y divide-slate-800 text-sm">
            {openReturns.map((o) => (
              <li key={o.doc.return.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <span>
                  <span className="font-semibold text-white">{o.doc.return.returnNumber}</span>
                  <span className="ml-2 text-slate-400">bill {o.sale.sale.invoiceNumber} · {o.doc.return.returnDate}</span>
                  <span className="ml-2"><StatusPill tone="amber">{o.doc.return.status}</StatusPill></span>
                </span>
                <span className="inline-flex gap-2">
                  <button type="button"
                    onClick={() => { setSale(o.sale); setDoc(o.doc); setDemo(false); setError(null); }}
                    className="rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-500">
                    Resume return
                  </button>
                  {['RECEIVED', 'UNDER_INSPECTION'].includes(o.doc.return.status) ? (
                    <button type="button"
                      onClick={async () => {
                        if (!window.confirm(`Cancel return ${o.doc.return.returnNumber}? This cannot be undone.`)) return;
                        const r = await cancelReturnAction(o.doc.return.id);
                        if (!r.ok) setError(r.error ?? 'Cancel refused.');
                        else window.location.reload();
                      }}
                      className="rounded-lg border border-red-500/60 px-4 py-2 text-sm font-medium text-red-300">
                      Cancel return
                    </button>
                  ) : null}
                </span>
              </li>
            ))}
          </ul>
        </Dashlet>
      ) : null}

      {step === 0 ? (
        <BillLookup backendReachable={backendReachable} onFound={found} />
      ) : null}

      {step === 0 && history.length > 0 ? (
        <div className="mt-4">
        <Dashlet title="Recent returns" pill={{ label: `${history.length} shown`, tone: 'neutral' }}>
          <ul className="divide-y divide-slate-800 text-sm">
            {history.map((h) => (
              <li key={h.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <span>
                  <span className="font-semibold text-white">{h.returnNumber}</span>
                  <span className="ml-2 text-slate-400">{h.returnDate} · {h.reasonCode}</span>
                </span>
                <StatusPill tone={h.status === 'CLOSED' ? 'green' : 'amber'}>{h.status}</StatusPill>
              </li>
            ))}
          </ul>
          <p className="mt-2 text-sm text-slate-400">Open returns above can be resumed — including finished outcomes waiting to be closed.</p>
        </Dashlet>
        </div>
      ) : null}

      {sale && (step === 1 || (doc && doc.return.status === 'RECEIVED')) ? (
        <ReceiveForm
          sale={sale}
          demo={demo}
          doc={doc}
          onDoc={changed}
          onError={failed}
        />
      ) : null}

      {sale && doc && doc.return.status === 'UNDER_INSPECTION' && (step === 2 || inspectAgain) ? (
        <InspectForm
          sale={sale}
          demo={demo}
          doc={doc}
          onDoc={changed}
          onError={failed}
        />
      ) : null}

      {sale && doc && (step === 3 || isOutcome) && !inspectAgain ? (
        <>
          <OutcomePanel
            sale={sale}
            demo={demo}
            doc={doc}
            onDoc={changed}
            onError={failed}
          />
          {doc.return.status === 'UNDER_INSPECTION' ? (
            <button
              type="button"
              onClick={() => setInspectAgain(true)}
              className="mt-4 rounded-lg border border-accent px-4 py-2 text-sm font-medium text-accent-soft"
            >
              Record another inspection
            </button>
          ) : null}
        </>
      ) : null}

      {sale && doc && doc.return.status === 'CLOSED' ? (
        <Dashlet
          title={`Return ${doc.return.returnNumber} — closed`}
          pill={{ label: 'CLOSED', tone: 'green' }}
        >
          <div className="space-y-2 text-sm">
            <p>
              The return is finished and closed — a closed return is never
              changed.
            </p>
            {doc.refunds.filter((r) => r.status === 'PROCESSED').length > 0 ? (
              <p>
                Refunded{' '}
                {formatInr(
                  doc.refunds
                    .filter((r) => r.status === 'PROCESSED')
                    .reduce((sum, r) => sum + r.amount, 0),
                )}{' '}
                to the customer.
              </p>
            ) : null}
            {doc.exchanges.length > 0 ? (
              <p>
                Replacement given: {doc.exchanges.length} exchange
                {doc.exchanges.length > 1 ? 's' : ''}.
              </p>
            ) : null}
            {doc.lines.reduce((sum, l) => sum + l.qtyRestocked, 0) +
              doc.lines.reduce((sum, l) => sum + l.qtyDisposed, 0) >
            0 ? (
              <p>
                {doc.lines.reduce((sum, l) => sum + l.qtyRestocked, 0)}{' '}
                item(s) back on the shelf;{' '}
                {doc.lines.reduce((sum, l) => sum + l.qtyDisposed, 0)}{' '}
                written off.
              </p>
            ) : null}
            <p className="text-slate-400">
              Next: check the stock after the return — the stock keeper
              sees the restocked goods once the return is recorded.
            </p>
            <p>
              <Link href="/app/dashboard/cashier">
                Back to the Cashier dashboard
              </Link>{' '}
              ·{' '}
              <button
                type="button"
                onClick={startOver}
                className="text-accent-soft underline"
              >
                Handle another return
              </button>
            </p>
          </div>
        </Dashlet>
      ) : null}

      {sale && doc && !demo && ['RECEIVED', 'UNDER_INSPECTION'].includes(doc.return.status) ? (
        <p className="mt-6">
          <button type="button"
            onClick={async () => {
              if (!window.confirm(`Cancel return ${doc.return.returnNumber}? This cannot be undone.`)) return;
              const r = await cancelReturnAction(doc.return.id);
              if (!r.ok) setError(r.error ?? 'Cancel refused.');
              else if (r.doc) { setDoc(r.doc); setError(null); }
            }}
            className="rounded-lg border border-red-500/60 px-4 py-2 text-sm font-medium text-red-300">
            Cancel this return
          </button>
        </p>
      ) : null}
      {sale && doc && doc.return.status === 'CANCELLED' ? (
        <p role="status" className="mt-6 rounded-lg border border-slate-600 bg-slate-800/60 px-4 py-3 text-sm text-slate-100">
          Return {doc.return.returnNumber} is CANCELLED — no stock or refund moved.
        </p>
      ) : null}

      {sale ? (
        <p className="mt-6 text-sm text-slate-400">
          <button
            type="button"
            onClick={startOver}
            className="text-accent-soft underline"
          >
            Start over with another bill
          </button>
        </p>
      ) : null}
    </div>
  );
}
