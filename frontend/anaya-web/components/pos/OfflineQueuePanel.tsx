// The offline queue panel — the till's outbox, on the sell page (live
// mode only). Queued sales are REAL sales waiting for the server, not
// demo figures: each row shows QUEUED / SYNCING / SYNCED / FAILED /
// CONFLICT, and a Sync button posts the draft to POS (idempotent replay
// by invoice + idempotency key) and records it in the POS offline-sync
// queue. Server sync conflicts surface here with a resolve action:
// server wins for masters, and the price charged on a bill never changes.
'use client';

import { useEffect, useRef, useState } from 'react';

import Dashlet from '@/components/ui/Dashlet';
import StatusPill, { type PillTone } from '@/components/ui/StatusPill';
import {
  listSyncConflictsAction,
  resolveSyncConflictAction,
  syncOfflineSaleAction,
} from './actions';
import {
  LocalStorageOfflineQueueStore,
  pendingEntries,
  removeEntry,
  updateEntry,
  type OfflineSaleDraft,
} from '@/lib/offline-queue';
import { formatInr, saleTotals } from './totals';

const STATUS_TONE: Record<OfflineSaleDraft['status'], PillTone> = {
  QUEUED: 'blue',
  SYNCING: 'amber',
  SYNCED: 'green',
  FAILED: 'red',
  CONFLICT: 'red',
};

type ServerConflict = {
  id: string;
  status: string;
  documentType?: string | null;
  documentId?: string | null;
};

const btnSecondary =
  'rounded-lg border border-teal-500/60 px-3 py-1.5 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:cursor-not-allowed disabled:opacity-40';

export default function OfflineQueuePanel({
  currentUser,
}: {
  currentUser: string;
}) {
  const storeRef = useRef<LocalStorageOfflineQueueStore | null>(null);
  if (storeRef.current === null) {
    storeRef.current = new LocalStorageOfflineQueueStore();
  }
  const [entries, setEntries] = useState<OfflineSaleDraft[]>([]);
  const [conflicts, setConflicts] = useState<ServerConflict[]>([]);
  const [syncing, setSyncing] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  function reload(): void {
    setEntries(storeRef.current?.load() ?? []);
  }

  async function loadConflicts(): Promise<void> {
    const result = await listSyncConflictsAction();
    if (result.ok) setConflicts(result.items);
  }

  async function syncOne(draft: OfflineSaleDraft): Promise<boolean> {
    const store = storeRef.current;
    if (!store) return false;
    updateEntry(store, draft.localId, { status: 'SYNCING', error: undefined });
    reload();
    const result = await syncOfflineSaleAction(draft);
    if (result.ok) {
      updateEntry(store, draft.localId, {
        status: 'SYNCED',
        serverSaleId: result.serverSaleId,
        syncedAt: new Date().toISOString(),
        error: undefined,
      });
      reload();
      return true;
    }
    updateEntry(store, draft.localId, {
      status: 'FAILED',
      error: result.error ?? 'Sync failed.',
    });
    reload();
    return false;
  }

  async function syncPending(): Promise<void> {
    const store = storeRef.current;
    if (!store || syncing) return;
    setError(null);
    setSyncing('all');
    const pending = pendingEntries(store.load());
    for (const draft of pending) {
      const ok = await syncOne(draft);
      if (!ok) {
        setError('One or more queued sales could not sync — retry them below.');
        break;
      }
    }
    setSyncing(null);
    void loadConflicts();
  }

  async function handleSyncOne(draft: OfflineSaleDraft): Promise<void> {
    if (syncing) return;
    setError(null);
    setSyncing(draft.localId);
    await syncOne(draft);
    setSyncing(null);
    void loadConflicts();
  }

  async function handleResolve(conflictId: string): Promise<void> {
    setError(null);
    const result = await resolveSyncConflictAction(conflictId);
    if (!result.ok) {
      setError(result.error ?? 'Could not resolve the conflict.');
      return;
    }
    setConflicts((prev) => prev.filter((c) => c.id !== conflictId));
    void loadConflicts();
  }

  function handleClear(localId: string): void {
    const store = storeRef.current;
    if (!store) return;
    removeEntry(store, localId);
    reload();
  }

  // The outbox is browser state, not React state: load it on mount and
  // subscribe for changes (the 'online' event, or the till queueing a
  // sale). Conflict loading is a promise callback, not a synchronous
  // setState in the effect body.
  useEffect(() => {
    reload();
    let cancelled = false;
    listSyncConflictsAction().then((result) => {
      if (!cancelled && result.ok) setConflicts(result.items);
    });
    const onOnline = () => {
      void syncPending();
    };
    const onQueueChanged = () => reload();
    window.addEventListener('online', onOnline);
    window.addEventListener('anaya-offline-queue-changed', onQueueChanged);
    return () => {
      cancelled = true;
      window.removeEventListener('online', onOnline);
      window.removeEventListener('anaya-offline-queue-changed', onQueueChanged);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const pending = pendingEntries(entries);
  const hasAnything = entries.length > 0 || conflicts.length > 0;

  return (
    <Dashlet
      title="Offline queue"
      pill={
        pending.length > 0
          ? { label: `${pending.length} waiting`, tone: 'amber' }
          : { label: 'Up to date', tone: 'green' }
      }
    >
      <p className="text-sm text-slate-300">
        Sales queued while the connection was down. They sync when the
        connection is back — a queued sale is not on the server yet.
      </p>
      {error ? (
        <p role="alert" className="mt-3 rounded-lg border border-red-900 bg-red-950/60 px-3 py-2 text-sm text-red-200">
          {error}
        </p>
      ) : null}
      {!hasAnything ? (
        <p className="mt-3 text-sm text-slate-400">
          Nothing queued. If the connection drops mid-sale, the sale is saved
          here and syncs itself when you are back online.
        </p>
      ) : (
        <>
          {entries.length > 0 ? (
            <ul className="mt-3 divide-y divide-slate-800 text-sm">
              {entries.map((e) => (
                <li key={e.localId} className="flex flex-wrap items-center gap-2 py-2">
                  <span className="font-medium">{e.invoiceNumber}</span>
                  <span className="text-slate-400">
                    {e.lines.length} {e.lines.length === 1 ? 'line' : 'lines'} ·{' '}
                    {formatInr(saleTotals(e.lines).grandTotal)}
                  </span>
                  <StatusPill tone={STATUS_TONE[e.status]}>{e.status}</StatusPill>
                  {e.status === 'FAILED' && e.error ? (
                    <span className="text-red-300">{e.error}</span>
                  ) : null}
                  {e.status === 'SYNCED' ? (
                    <span className="text-slate-400">
                      on the server
                      {e.serverSaleId ? ` · ${e.serverSaleId.slice(0, 8)}…` : ''}
                    </span>
                  ) : null}
                  <span className="ml-auto flex gap-2">
                    {(e.status === 'QUEUED' || e.status === 'FAILED') ? (
                      <button
                        type="button"
                        className={btnSecondary}
                        onClick={() => void handleSyncOne(e)}
                        disabled={syncing !== null}
                      >
                        Sync now
                      </button>
                    ) : null}
                    {e.status === 'SYNCED' ? (
                      <button
                        type="button"
                        className={btnSecondary}
                        onClick={() => handleClear(e.localId)}
                      >
                        Clear
                      </button>
                    ) : null}
                  </span>
                </li>
              ))}
            </ul>
          ) : null}
          {pending.length > 0 ? (
            <button
              type="button"
              className="mt-3 rounded-lg bg-teal-500 px-4 py-2 font-semibold text-[#0b1220] hover:bg-teal-400 disabled:cursor-not-allowed disabled:opacity-40"
              onClick={() => void syncPending()}
              disabled={syncing !== null}
            >
              Sync all ({pending.length})
            </button>
          ) : null}
          {conflicts.length > 0 ? (
            <div className="mt-4">
              <h3 className="text-sm font-semibold text-white">Sync conflicts</h3>
              <p className="mt-1 text-sm text-slate-400">
                Server wins for masters — the price charged on a bill never
                changes.
              </p>
              <ul className="mt-2 divide-y divide-slate-800 text-sm">
                {conflicts.map((c) => (
                  <li key={c.id} className="flex flex-wrap items-center gap-2 py-2">
                    <span className="font-medium">
                      {c.documentType ?? 'Document'} {c.documentId?.slice(0, 8) ?? c.id.slice(0, 8)}…
                    </span>
                    <StatusPill tone="red">{c.status}</StatusPill>
                    <button
                      type="button"
                      className={`${btnSecondary} ml-auto`}
                      onClick={() => void handleResolve(c.id)}
                    >
                      Resolve — server wins
                    </button>
                  </li>
                ))}
              </ul>
            </div>
          ) : null}
        </>
      )}
      <p className="mt-3 text-xs text-slate-500">
        Signed in as {currentUser.slice(0, 8)}… — resolutions are recorded
        against your user id.
      </p>
    </Dashlet>
  );
}
