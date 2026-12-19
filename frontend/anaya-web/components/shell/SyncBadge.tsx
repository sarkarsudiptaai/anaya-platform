'use client';

// Global sync visibility (S-E4.6): queued/failed/conflict counts,
// last sync and pack version on every screen, from the durable
// IndexedDB queue on this device. Links to the till queue panel.
import Link from 'next/link';
import { useCallback, useEffect, useState } from 'react';
import {
  QUEUE_CHANGED_EVENT,
  loadQueue,
  queueAgeEscalation,
  queueSummary,
  type QueueSummary,
} from '@/lib/offline-queue';
import { loadPackMeta, packAgeLabel, type PackMeta } from '@/lib/master-pack';

export default function SyncBadge() {
  const [summary, setSummary] = useState<QueueSummary | null>(null);
  const [escalation, setEscalation] = useState<'none' | 'warn' | 'escalate'>('none');
  const [packMeta, setPackMeta] = useState<PackMeta | null>(null);
  const [online, setOnline] = useState(true);
  const [storageError, setStorageError] = useState<string | null>(null);

  const refresh = useCallback(async () => {
    try {
      const entries = await loadQueue();
      setSummary(queueSummary(entries));
      setEscalation(queueAgeEscalation(entries));
      setPackMeta(await loadPackMeta());
      setStorageError(null);
    } catch (error) {
      setStorageError(
        error instanceof Error ? error.message : 'Offline storage unavailable.',
      );
    }
  }, []);

  useEffect(() => {
    void (async () => {
      setOnline(navigator.onLine);
      await refresh();
    })();
    const onOnline = () => setOnline(true);
    const onOffline = () => setOnline(false);
    window.addEventListener('online', onOnline);
    window.addEventListener('offline', onOffline);
    window.addEventListener(QUEUE_CHANGED_EVENT, refresh);
    const timer = window.setInterval(() => void refresh(), 60_000);
    return () => {
      window.removeEventListener('online', onOnline);
      window.removeEventListener('offline', onOffline);
      window.removeEventListener(QUEUE_CHANGED_EVENT, refresh);
      window.clearInterval(timer);
    };
  }, [refresh]);

  if (storageError) {
    return (
      <Link
        href="/app/pos/sell#offline-queue"
        role="alert"
        className="rounded-lg border border-red-900 bg-red-950/60 px-3 py-1.5 text-xs font-semibold text-red-200 no-underline"
        title={storageError}
      >
        Offline storage error
      </Link>
    );
  }
  if (!summary) return null;

  const pending = summary.queued + summary.failed + summary.conflict;
  const tone =
    summary.failed > 0 || escalation === 'escalate'
      ? 'border-red-900 bg-red-950/60 text-red-200'
      : pending > 0 || !online
        ? 'border-amber-500 bg-amber-500/10 text-amber-200'
        : 'border-panel-border bg-panel text-muted';
  const label = !online
    ? `Offline · ${pending} queued`
    : pending > 0
      ? `${summary.queued} queued · ${summary.failed} failed · ${summary.conflict} conflict`
      : 'Synced';
  const title = [
    packAgeLabel(packMeta),
    summary.lastSyncedAt
      ? `last sync ${new Date(summary.lastSyncedAt).toLocaleString('en-IN')}`
      : 'no sync yet on this device',
    summary.oldestPendingAt
      ? `oldest pending since ${new Date(summary.oldestPendingAt).toLocaleString('en-IN')}`
      : null,
  ]
    .filter(Boolean)
    .join(' · ');

  return (
    <Link
      href="/app/pos/sell#offline-queue"
      className={`rounded-lg border px-3 py-1.5 text-xs font-semibold no-underline ${tone}`}
      title={title}
    >
      {label}
    </Link>
  );
}
