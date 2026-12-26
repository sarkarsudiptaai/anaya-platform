// Close the day — day step 6 (route /app/pos/close-day).
// Wording follows day/close-day.html: "Count the cash, check it against
// the day's bills, and close the till."
//
// Slice 6 blind close (S-E5.6): expected cash is NEVER shown or
// pre-filled before the count. The cashier counts denominations, the
// service computes expected (incl. refunds/payouts/drops) and variance,
// and only then is the difference revealed.
'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';

import Dashlet from '@/components/ui/Dashlet';
import StatusPill from '@/components/ui/StatusPill';
import type { CloseMode, CloseResult, DaySummary } from '@/lib/pos-close-api';
import type { DaySession } from '@/lib/api';
import { formatInr } from './totals';
import { loadQueue, queueSummary, type QueueSummary } from '@/lib/offline-queue';

const METHOD_LABELS: Record<string, string> = {
  CASH: 'Cash',
  UPI: 'UPI',
  CARD: 'Card',
  VOUCHER: 'Voucher',
  CREDIT: 'Credit (udhaar)',
  POINTS: 'Points',
  COUPON: 'Coupon',
};

const METHOD_ORDER = ['CASH', 'UPI', 'CARD', 'VOUCHER', 'CREDIT', 'POINTS', 'COUPON'];

type Checklist = {
  counted: boolean;
  agreed: boolean;
  filed: boolean;
};

const CHECKLIST_ITEMS: { key: keyof Checklist; label: string }[] = [
  { key: 'counted', label: 'I counted the cash in the till.' },
  { key: 'agreed', label: 'Card and UPI totals agree with the terminal.' },
  { key: 'filed', label: 'Receipts are filed.' },
];

function formatTime(iso: string): string {
  return new Date(iso).toLocaleString('en-IN', {
    day: '2-digit',
    month: 'short',
    hour: '2-digit',
    minute: '2-digit',
  });
}

function varianceWords(variance: number): { text: string; tone: 'green' | 'amber' | 'red' } {
  if (variance === 0) {
    return { text: 'Even — the count agrees with the bills.', tone: 'green' };
  }
  if (variance > 0) {
    return {
      text: `${formatInr(variance)} over — more cash than the bills say.`,
      tone: 'amber',
    };
  }
  return {
    text: `${formatInr(-variance)} short — less cash than the bills say. Tell the manager.`,
    tone: 'red',
  };
}

export default function CloseDay({
  mode,
  summary,
  storeLabel,
  tillLabel,
  closeDay,
}: {
  mode: CloseMode;
  summary: DaySummary;
  storeLabel: string;
  tillLabel: string;
  closeDay: (
    mode: CloseMode,
    sessionId: string,
    closingCash: number,
    expectedCash: number,
    override?: {
      forceCloseReason: string;
      approverToken: string;
      denominations?: string | null;
      varianceReason?: string | null;
    },
  ) => Promise<CloseResult>;
}) {
  const { session, expectedCash } = summary;
  const [closingCash, setClosingCash] = useState('');
  const [denominations, setDenominations] = useState<Record<string, string>>({});
  const [varianceReason, setVarianceReason] = useState('');
  const [checklist, setChecklist] = useState<Checklist>({
    counted: false,
    agreed: false,
    filed: false,
  });
  const [closing, setClosing] = useState(false);
  const [forceReason, setForceReason] = useState('');
  const [approverToken, setApproverToken] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [closed, setClosed] = useState<DaySession | null>(null);
  const [queue, setQueue] = useState<QueueSummary | null>(null);

  // Slice 5: pending offline documents on this device block a clean
  // close server-side (drafts/queue/conflicts/rejected ingestions);
  // show them before the cashier counts.
  useEffect(() => {
    void (async () => {
      try {
        setQueue(queueSummary(await loadQueue()));
      } catch {
        setQueue(null);
      }
    })();
  }, []);

  const denominationCounts = Object.fromEntries(
    Object.entries(denominations)
      .map(([d, c]) => [d, Number(c) || 0])
      .filter(([, c]) => (c as number) > 0),
  ) as Record<string, number>;
  const denominationSum = Object.entries(denominationCounts).reduce(
    (sum, [d, c]) => sum + Number(d) * c, 0);
  const parsed = denominationSum > 0
    ? denominationSum
    : closingCash.trim() === '' ? NaN : Number(closingCash);
  const amountValid = Number.isFinite(parsed) && parsed >= 0;
  // Blind: no variance preview before the server reveals it at close.

  const allChecked = CHECKLIST_ITEMS.every((item) => checklist[item.key]);
  const canClose = allChecked && amountValid && !closing && closed === null;

  async function handleClose() {
    if (!canClose) return;
    setClosing(true);
    setError(null);
    const result = await closeDay(mode, session.id, parsed, expectedCash, {
      forceCloseReason: forceReason.trim(),
      approverToken: approverToken.trim(),
      denominations: denominationSum > 0
        ? JSON.stringify(denominationCounts) : null,
      varianceReason: varianceReason.trim() || null,
    });
    setClosing(false);
    if (result.ok && result.session !== null) {
      setClosed(result.session);
    } else {
      setError(result.error ?? 'Closing the day failed.');
    }
  }

  if (closed !== null) {
    const closedVariance = closed.variance ?? 0;
    const closedView = varianceWords(closedVariance);
    return (
      <div>
        <Dashlet
          title="Day closed"
          pill={{ label: 'CLOSED', tone: 'green' }}
        >
          <p className="m-0 text-sm text-muted">
            {storeLabel} · {tillLabel} · opened {formatTime(closed.openedAt)}
            {closed.closedAt !== null
              ? ` · closed ${formatTime(closed.closedAt)}`
              : null}
          </p>
          <table className="mt-3 w-full border-collapse text-sm">
            <tbody>
              <tr className="border-b border-panel-border">
                <td className="py-2 text-muted">Opening cash</td>
                <td className="py-2 text-right">
                  {formatInr(closed.openingCash)}
                </td>
              </tr>
              <tr className="border-b border-panel-border">
                <td className="py-2 text-muted">Cash taken today</td>
                <td className="py-2 text-right">
                  {formatInr(summary.cashTaken)}
                </td>
              </tr>
              <tr className="border-b border-panel-border">
                <td className="py-2 text-muted">Expected cash</td>
                <td className="py-2 text-right">
                  {formatInr(closed.expectedCash ?? expectedCash)}
                </td>
              </tr>
              <tr className="border-b border-panel-border">
                <td className="py-2 text-muted">Closing cash counted</td>
                <td className="py-2 text-right">
                  {formatInr(closed.closingCash ?? parsed)}
                </td>
              </tr>
              <tr>
                <td className="py-2 text-muted">Variance</td>
                <td className="py-2 text-right">
                  <StatusPill tone={closedView.tone}>
                    {closedVariance === 0
                      ? 'Even'
                      : `${closedVariance > 0 ? '+' : '−'}${formatInr(Math.abs(closedVariance))}`}
                  </StatusPill>
                </td>
              </tr>
            </tbody>
          </table>
          <p className="mb-0 mt-3 text-sm">{closedView.text}</p>
          {mode === 'demo' ? (
            <p className="mb-0 mt-2">
              <StatusPill tone="amber">Demo — not a real close</StatusPill>
            </p>
          ) : null}
        </Dashlet>
        <p className="mt-4">
          <Link href="/app/dashboard/cashier">
            Back to the Cashier dashboard
          </Link>
        </p>
      </div>
    );
  }

  // Known order first, then any other method the service recorded —
  // POINTS/COUPON (and future tenders) must never vanish from the mix.
  const mixMethods = [
    ...METHOD_ORDER.filter((m) => (summary.paymentMix[m] ?? 0) > 0),
    ...Object.keys(summary.paymentMix).filter(
      (m) => !METHOD_ORDER.includes(m) && (summary.paymentMix[m] ?? 0) > 0),
  ];
  const mixTotal = mixMethods.reduce(
    (sum, m) => sum + (summary.paymentMix[m] ?? 0),
    0,
  );

  return (
    <div>
      {queue && queue.queued + queue.failed + queue.conflict > 0 ? (
        <p role="alert" className="mb-3 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm font-semibold text-amber-200">
          {queue.queued} queued · {queue.failed} failed · {queue.conflict}{' '}
          conflict offline documents on this device ({formatInr(queue.pendingValue)}).
          Sync them from the sell screen before closing — the server blocks
          a clean close while they are open (manager force-close excepted).
        </p>
      ) : null}
      <div className="mb-3 grid grid-cols-2 gap-3 lg:grid-cols-4">
        <div className="rounded-[10px] border border-panel-border bg-panel px-4 py-3">
          <p className="m-0 text-[13px] text-muted">Bills today</p>
          <p className="m-0 text-[28px] font-bold leading-tight text-ink-strong">
            {summary.billsToday}
          </p>
          <p className="m-0 text-[13px] text-muted">
            {summary.voidedCount > 0
              ? `${summary.voidedCount} voided bill${summary.voidedCount === 1 ? '' : 's'} excluded`
              : 'No voided bills'}
          </p>
        </div>
        <div className="rounded-[10px] border border-panel-border bg-panel px-4 py-3">
          <p className="m-0 text-[13px] text-muted">Sales today</p>
          <p className="m-0 text-[28px] font-bold leading-tight text-ink-strong">
            {formatInr(summary.salesTotal)}
          </p>
          <p className="m-0 text-[13px] text-muted">
            Opening cash {formatInr(session.openingCash)}
          </p>
        </div>
        <div className="rounded-[10px] border border-panel-border bg-panel px-4 py-3">
          <p className="m-0 text-[13px] text-muted">Cash taken</p>
          <p className="m-0 text-[28px] font-bold leading-tight text-ink-strong">
            {formatInr(summary.cashTaken)}
          </p>
          <p className="m-0 text-[13px] text-muted">
            Cash in the till from today&apos;s bills
          </p>
        </div>
        <div className="rounded-[10px] border border-panel-border bg-panel px-4 py-3">
          <p className="m-0 text-[13px] text-muted">Blind count</p>
          <p className="m-0 text-[28px] font-bold leading-tight text-ink-strong">
            Count first
          </p>
          <p className="m-0 text-[13px] text-muted">
            Expected cash is revealed by the service only after you close
          </p>
        </div>
      </div>

      <Dashlet title="How the day was paid">
        {mixMethods.length === 0 ? (
          <p className="m-0 text-sm text-muted">
            No payments taken yet — only authorised or captured payments
            count, and voided sales are excluded.
          </p>
        ) : (
          <table className="w-full border-collapse text-sm">
            <tbody>
              {mixMethods.map((method) => (
                <tr
                  key={method}
                  className="border-b border-panel-border last:border-b-0"
                >
                  <td className="py-2 text-muted">
                    {METHOD_LABELS[method] ?? method}
                  </td>
                  <td className="py-2 text-right">
                    {formatInr(summary.paymentMix[method] ?? 0)}
                  </td>
                </tr>
              ))}
              <tr>
                <td className="py-2 font-semibold">Total paid</td>
                <td className="py-2 text-right font-semibold">
                  {formatInr(mixTotal)}
                </td>
              </tr>
            </tbody>
          </table>
        )}
        <p className="mb-0 mt-2 text-[13px] text-muted">
          Card and UPI are shown separately, so the bank money can be
          matched later. Cash taken counts only up to each bill&apos;s total
          — the change given back is not cash held.
        </p>
      </Dashlet>

      <div className="mt-3 rounded-[10px] border border-panel-border bg-panel px-4 py-3.5">
        <h2 className="mb-1 text-base font-semibold text-ink-strong">
          Count the cash and close
        </h2>
        <p className="m-0 text-sm text-muted">
          {storeLabel} · {tillLabel} · opened {formatTime(session.openedAt)}
        </p>
        <label
          htmlFor="closing-cash"
          className="mt-3 block text-sm font-semibold"
        >
          Cash counted in the till
        </label>
        <input
          id="closing-cash"
          type="number"
          min={0}
          step="any"
          inputMode="decimal"
          value={closingCash}
          onChange={(e) => setClosingCash(e.target.value)}
          className="mt-1 w-full max-w-[420px] rounded-md border border-panel-border bg-panel px-3 py-2 text-[15px]"
        />
        <div className="mt-3 grid max-w-[560px] grid-cols-3 gap-2 sm:grid-cols-5">
          {['500', '200', '100', '50', '20', '10', '5', '2', '1'].map((d) => (
            <label key={d} className="text-sm">
              ₹{d} ×
              <input type="number" min={0} inputMode="numeric"
                aria-label={`Count of ${d} rupee notes`}
                value={denominations[d] ?? ''}
                onChange={(e) => setDenominations((prev) => ({ ...prev, [d]: e.target.value }))}
                className="mt-1 w-full rounded-md border border-panel-border bg-panel px-2 py-1.5" />
            </label>
          ))}
        </div>
        {denominationSum > 0 ? (
          <p className="mb-0 mt-2 text-sm text-muted">
            Denomination total {formatInr(denominationSum)} — this is your counted cash.
          </p>
        ) : null}
        <label htmlFor="variance-reason" className="mt-3 block text-sm font-semibold">
          Variance reason (if the count may differ)
        </label>
        <input id="variance-reason" type="text" value={varianceReason}
          onChange={(e) => setVarianceReason(e.target.value)}
          placeholder="Required when variance is beyond the threshold"
          className="mt-1 w-full max-w-[420px] rounded-md border border-panel-border bg-panel px-3 py-2 text-[15px]"
          autoComplete="off" />
        <p className="mb-0 mt-2 text-sm text-muted">
          Count the cash blind — the difference is revealed after closing.
        </p>
        <fieldset className="mt-3 border-0 p-0">
          <legend className="text-sm font-semibold">
            Before you close
          </legend>
          {CHECKLIST_ITEMS.map((item) => (
            <label
              key={item.key}
              className="mt-2 flex items-start gap-2 text-sm"
            >
              <input
                type="checkbox"
                checked={checklist[item.key]}
                onChange={(e) =>
                  setChecklist((c) => ({ ...c, [item.key]: e.target.checked }))
                }
                className="mt-0.5"
              />
              {item.label}
            </label>
          ))}
        </fieldset>
        <p className="mt-3 text-sm text-muted">
          If the cash count and the bills don&apos;t agree, write down the
          difference and tell the manager. Don&apos;t change a bill to make
          it agree.
        </p>
        {error !== null ? (
          <p role="alert" className="text-sm font-semibold text-danger-soft">
            {error}
          </p>
        ) : null}
        {mode === 'live' ? (
          <details className="mt-3">
            <summary className="cursor-pointer text-sm font-semibold">
              Manager force-close (drafts or unsynced bills block closing)
            </summary>
            <label htmlFor="force-reason" className="mt-2 block text-sm font-semibold">
              Reason
            </label>
            <input
              id="force-reason"
              type="text"
              value={forceReason}
              onChange={(e) => setForceReason(e.target.value)}
              className="mt-1 w-full max-w-[420px] rounded-md border border-panel-border bg-panel px-3 py-2 text-[15px]"
              autoComplete="off"
            />
            <label htmlFor="force-approver" className="mt-2 block text-sm font-semibold">
              Manager approval token
            </label>
            <input
              id="force-approver"
              type="password"
              value={approverToken}
              onChange={(e) => setApproverToken(e.target.value)}
              placeholder="Manager pastes their sign-in token"
              className="mt-1 w-full max-w-[420px] rounded-md border border-panel-border bg-panel px-3 py-2 text-[15px]"
              autoComplete="off"
            />
          </details>
        ) : null}
        <button
          type="button"
          onClick={() => void handleClose()}
          disabled={!canClose}
          className="mt-2 rounded-lg bg-teal-500 px-4 py-2 font-semibold text-[#0b1220] hover:bg-teal-400 disabled:cursor-not-allowed disabled:opacity-40"
        >
          {closing ? 'Closing…' : 'Close the day'}
        </button>
        {!allChecked && amountValid ? (
          <p className="mb-0 mt-2 text-[13px] text-muted">
            Tick all three checks above to close the day.
          </p>
        ) : null}
      </div>
    </div>
  );
}
