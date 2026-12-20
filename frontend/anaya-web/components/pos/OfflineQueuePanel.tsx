// The offline queue panel — the till's durable outbox (Slice 5).
// IndexedDB queue + enrolled device identity + master pack + ingestion
// sync with per-document ack/reject. Queued documents are REAL and not
// on the server until acked SYNCED with a server identity. FAILED /
// CONFLICT entries clear only after export + manager override.
'use client';

import { useCallback, useEffect, useRef, useState } from 'react';

import Dashlet from '@/components/ui/Dashlet';
import StatusPill, { type PillTone } from '@/components/ui/StatusPill';
import {
  enrolDeviceAction,
  heartbeatAction,
  ingestBatchAction,
  listSyncConflictsAction,
  offlinePolicyAction,
  packAckAction,
  packDeltaAction,
  packSnapshotAction,
  resolveSyncConflictAction,
} from './actions';
import {
  QUEUE_CHANGED_EVENT,
  allocateSequence,
  enqueueDraft,
  exportQueue,
  loadQueue,
  migrateLegacyQueue,
  newOfflineDraft,
  queueAgeEscalation,
  queueSummary,
  removeDraft,
  updateDraft,
  type OfflineSaleDraft,
} from '@/lib/offline-queue';
import {
  DEFAULT_OFFLINE_POLICY,
  applyIngestResult,
  applyTransportFailure,
  dueEntries,
  loadDeviceIdentity,
  saveDeviceIdentity,
  toIngestDocument,
  type DeviceIdentity,
  type OfflinePolicy,
} from '@/lib/device-sync';
import {
  applyPackEntries,
  loadPackMeta,
  packAgeLabel,
  replacePackSnapshot,
  type PackMeta,
} from '@/lib/master-pack';
import { formatInr } from './totals';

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
  conflictType?: string | null;
  detail?: string | null;
  deviceId?: string | null;
};

const btn =
  'rounded-lg border border-teal-500/60 px-3 py-1.5 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:cursor-not-allowed disabled:opacity-40';
const input =
  'rounded-lg border border-slate-700 bg-[#0b1220] px-3 py-1.5 text-sm text-slate-100';

export default function OfflineQueuePanel({
  currentUser,
  storeId,
  tillId,
  daySessionId,
}: {
  currentUser: string;
  storeId?: string;
  tillId?: string;
  daySessionId?: string | null;
}) {
  const [entries, setEntries] = useState<OfflineSaleDraft[]>([]);
  const [conflicts, setConflicts] = useState<ServerConflict[]>([]);
  const [identity, setIdentity] = useState<DeviceIdentity | null>(null);
  const [packMeta, setPackMeta] = useState<PackMeta | null>(null);
  const [policy, setPolicy] = useState<OfflinePolicy>(DEFAULT_OFFLINE_POLICY);
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [deviceCode, setDeviceCode] = useState('');
  const [enrolmentCode, setEnrolmentCode] = useState('');
  const [managerName, setManagerName] = useState('');
  const [managerReason, setManagerReason] = useState('');
  const [docType, setDocType] = useState<'RETURN' | 'COUNT'>('RETURN');
  const [docReference, setDocReference] = useState('');
  const [docValue, setDocValue] = useState('');
  const [docLines, setDocLines] = useState('');
  const syncingRef = useRef(false);

  const reload = useCallback(async () => {
    try {
      await migrateLegacyQueue();
      setEntries(await loadQueue());
      setIdentity(await loadDeviceIdentity());
      setPackMeta(await loadPackMeta());
    } catch (e) {
      setError(
        e instanceof Error
          ? `Offline storage error: ${e.message}`
          : 'Offline storage error.',
      );
    }
  }, []);

  const reloadConflicts = useCallback(async () => {
    const result = await listSyncConflictsAction();
    if (result.ok) setConflicts(result.items);
  }, []);

  useEffect(() => {
    void (async () => {
      await reload();
      await reloadConflicts();
    })();
    const onChanged = () => void reload();
    window.addEventListener(QUEUE_CHANGED_EVENT, onChanged);
    return () => window.removeEventListener(QUEUE_CHANGED_EVENT, onChanged);
  }, [reload, reloadConflicts]);

  const summary = queueSummary(entries);
  const escalation = queueAgeEscalation(entries);

  async function handleEnrol(): Promise<void> {
    setBusy('enrol');
    setError(null);
    try {
      const result = await enrolDeviceAction({
        deviceCode: deviceCode.trim(),
        enrolmentCode: enrolmentCode.trim(),
      });
      if (!result.ok) {
        setError(result.error);
        return;
      }
      const enrolled: DeviceIdentity = {
        deviceId: result.data.device.id,
        deviceCode: result.data.device.deviceCode,
        credential: result.data.deviceCredential,
        storeId: result.data.device.storeId,
        tillId: result.data.device.tillId,
        deviceType: result.data.device.deviceType,
        effectivePriceListId: result.data.device.effectivePriceListId,
        enrolledAt: new Date().toISOString(),
      };
      await saveDeviceIdentity(enrolled);
      setIdentity(enrolled);
      setEnrolmentCode('');
      setNote(
        `This browser is enrolled as ${enrolled.deviceCode}. Sync the master pack next.`,
      );
      await syncPack(enrolled);
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Enrolment failed.');
    } finally {
      setBusy(null);
    }
  }

  async function syncPack(who: DeviceIdentity): Promise<void> {
    const meta = await loadPackMeta();
    if (!meta || meta.deviceId !== who.deviceId) {
      const snapshot = await packSnapshotAction(who.deviceId, who.credential);
      if (!snapshot.ok) {
        setError(`Master pack download failed: ${snapshot.error}`);
        return;
      }
      const next = await replacePackSnapshot(snapshot.data.entries, {
        deviceId: who.deviceId,
        storeId: snapshot.data.storeId,
        effectivePriceListId: snapshot.data.effectivePriceListId,
        version: snapshot.data.packVersion,
        appliedAt: new Date().toISOString(),
        hasForcedChanges: false,
      });
      await packAckAction(who.deviceId, who.credential, next.version);
      setPackMeta(next);
      setNote(`Master pack v${next.version} stored on this device.`);
      return;
    }
    const delta = await packDeltaAction(who.deviceId, who.credential, meta.version);
    if (!delta.ok) {
      setError(`Master pack sync failed: ${delta.error}`);
      return;
    }
    const next = await applyPackEntries(delta.data.entries, {
      ...meta,
      version: delta.data.packVersion,
    });
    // Ack only after the durable write above resolved.
    await packAckAction(who.deviceId, who.credential, next.version);
    setPackMeta(next);
    setNote(
      delta.data.entries.length
        ? `Master pack updated to v${next.version} (${delta.data.entries.length} changes).`
        : `Master pack already at v${next.version}.`,
    );
  }

  async function handleSyncPack(): Promise<void> {
    if (!identity) return;
    setBusy('pack');
    setError(null);
    try {
      await syncPack(identity);
      const policyResult = await offlinePolicyAction(
        identity.deviceId,
        identity.credential,
      );
      if (policyResult.ok) setPolicy(policyResult.data);
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Pack sync failed.');
    } finally {
      setBusy(null);
    }
  }

  async function handleSyncQueue(): Promise<void> {
    if (!identity || syncingRef.current) return;
    const due = dueEntries(entries);
    if (due.length === 0) {
      setNote('Nothing due to sync (backoff may be holding retries).');
      return;
    }
    syncingRef.current = true;
    setBusy('sync');
    setError(null);
    try {
      for (const entry of due) {
        await updateDraft(entry.localId, { status: 'SYNCING' });
      }
      setEntries(await loadQueue());
      const result = await ingestBatchAction(
        identity.deviceId,
        identity.credential,
        due.map(toIngestDocument),
      );
      if (!result.ok) {
        for (const entry of due) {
          const failed = applyTransportFailure(entry, result.error);
          await updateDraft(entry.localId, failed);
        }
        setError(`Sync failed: ${result.error} Documents stay queued.`);
      } else {
        for (const ack of result.data.results) {
          const entry = due.find((e) => e.localId === ack.clientDocumentId);
          if (!entry) continue;
          const applied = applyIngestResult(entry, ack);
          await updateDraft(entry.localId, applied);
        }
        const accepted = result.data.results.filter(
          (r) => r.outcome !== 'REJECTED',
        ).length;
        setNote(
          `Server acknowledged ${accepted}/${result.data.results.length} documents.`,
        );
      }
      const fresh = await loadQueue();
      setEntries(fresh);
      const freshSummary = queueSummary(fresh);
      await heartbeatAction(identity.deviceId, identity.credential, {
        queueDepth: freshSummary.queued + freshSummary.failed,
        queueOldestAt: freshSummary.oldestPendingAt,
        queueValue: freshSummary.pendingValue,
      });
      await reloadConflicts();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Sync failed.');
    } finally {
      syncingRef.current = false;
      setBusy(null);
    }
  }

  async function handleExport(): Promise<void> {
    try {
      const json = await exportQueue();
      const blob = new Blob([json], { type: 'application/json' });
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = `anaya-offline-queue-${new Date().toISOString()}.json`;
      link.click();
      URL.revokeObjectURL(url);
      setEntries(await loadQueue());
      setNote('Queue exported. Keep the file — it is the recovery copy.');
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Export failed.');
    }
  }

  async function handleRemove(entry: OfflineSaleDraft): Promise<void> {
    setError(null);
    try {
      const next = await removeDraft(entry.localId, {
        managerOverride:
          managerName.trim() && managerReason.trim()
            ? { approverName: managerName.trim(), reason: managerReason.trim() }
            : null,
      });
      setEntries(next);
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not clear the entry.');
    }
  }

  async function handleCaptureDocument(): Promise<void> {
    if (!identity) {
      setError('Enrol this device first — offline documents bind to it.');
      return;
    }
    const value = Number(docValue);
    if (!docReference.trim() || !Number.isFinite(value) || value < 0) {
      setError('Give a reference and a value (0 for a count).');
      return;
    }
    // Slice 14: offline RETURN must carry source sale id + scanned lines
    // (skuId:qty per line) or Returns would have to guess.
    const parsedLines = docLines.split('\n').map((l) => l.trim()).filter(Boolean)
      .map((l) => {
        const [skuId, qty] = l.split(':').map((x) => x.trim());
        return { skuId, qty: Number(qty) };
      });
    if (docType === 'RETURN'
      && (parsedLines.length === 0
        || parsedLines.some((l) => !l.skuId || !(l.qty > 0)))) {
      setError('Offline return needs scanned lines: one skuId:qty per line, and the source sale id as reference.');
      return;
    }
    if (docType === 'RETURN' && value > policy.offlineReturnCap) {
      setError(
        `Offline returns are capped at ${formatInr(policy.offlineReturnCap)} — this return needs a connection/manager.`,
      );
      return;
    }
    try {
      const sequence = await allocateSequence();
      const draft = newOfflineDraft({
        documentType: docType,
        deviceSequence: sequence,
        deviceId: identity.deviceId,
        invoiceNumber: '',
        idempotencyKey: `offline-${docType.toLowerCase()}-${sequence}-${Date.now()}`,
        storeId: storeId ?? identity.storeId,
        tillId: tillId ?? identity.tillId ?? '',
        daySessionId: daySessionId ?? null,
        cashierId: currentUser,
        packVersionUsed: packMeta?.version ?? null,
        reference: docReference.trim(),
        lines: docType === 'RETURN'
          ? parsedLines.map((l) => ({
              skuId: l.skuId, qty: l.qty, unitPrice: 0, discount: 0,
              taxRate: 0, batchId: null,
            }))
          : [],
        payments: [],
        grandTotal: value,
      });
      setEntries(await enqueueDraft(draft));
      setDocReference('');
      setDocValue('');
      setNote(`${docType} queued — it syncs once, with a server ack.`);
    } catch (e) {
      setError(
        e instanceof Error
          ? `NOT saved: ${e.message}`
          : 'NOT saved: storage failed.',
      );
    }
  }

  async function handleResolve(
    conflict: ServerConflict,
    action: string,
  ): Promise<void> {
    setBusy(conflict.id);
    setError(null);
    const result = await resolveSyncConflictAction(
      conflict.id,
      action,
      action === 'REPOST_TO_SESSION' ? (daySessionId ?? null) : null,
    );
    setBusy(null);
    if (!result.ok) {
      setError(result.error ?? 'Could not resolve the conflict.');
      return;
    }
    setNote(`Conflict resolved: ${action}.`);
    await reloadConflicts();
  }

  return (
    <div id="offline-queue">
      <Dashlet
        title="Offline queue & device sync"
        pill={{
          label: identity ? identity.deviceCode : 'NOT ENROLLED',
          tone: identity ? 'green' : 'amber',
        }}
      >
        {error ? (
          <p role="alert" className="mb-3 rounded-lg border border-red-900 bg-red-950/60 px-3 py-2 text-sm text-red-200">
            {error}
          </p>
        ) : null}
        {note ? (
          <p role="status" className="mb-3 rounded-lg border border-teal-500/50 bg-teal-500/10 px-3 py-2 text-sm text-teal-200">
            {note}
          </p>
        ) : null}
        {escalation !== 'none' ? (
          <p role="alert" className="mb-3 rounded-lg border border-amber-500 bg-amber-500/10 px-3 py-2 text-sm font-semibold text-amber-200">
            {escalation === 'escalate'
              ? 'ESCALATION: offline documents have waited over 72 hours. Sync now or export the queue and call the manager.'
              : 'Offline documents have waited over 24 hours — sync as soon as possible.'}
          </p>
        ) : null}

        <p className="text-sm text-slate-300">
          {summary.queued} queued · {summary.failed} failed ·{' '}
          {summary.conflict} conflict · {summary.synced} synced · pending{' '}
          {formatInr(summary.pendingValue)} · {packAgeLabel(packMeta)}
        </p>
        <p className="mt-1 text-xs text-slate-400">
          Works offline: selling from the master pack, capped returns,
          counts. Needs connection: enrolment, pack sync, ingestion ack,
          conflict resolution. A queued document is real but not on the
          server until it shows SYNCED with a server id.
        </p>

        {!identity ? (
          <div className="mt-3 flex flex-wrap items-center gap-2">
            <input
              className={input}
              placeholder="Device code (e.g. TILL-01)"
              value={deviceCode}
              onChange={(e) => setDeviceCode(e.target.value)}
            />
            <input
              className={input}
              placeholder="One-time enrolment code"
              value={enrolmentCode}
              onChange={(e) => setEnrolmentCode(e.target.value)}
            />
            <button
              type="button"
              className={btn}
              disabled={busy !== null || !deviceCode.trim() || !enrolmentCode.trim()}
              onClick={() => void handleEnrol()}
            >
              Enrol this device
            </button>
            <span className="text-xs text-slate-400">
              Create the device on the Devices page to get the code.
              Offline sales need an enrolled device.
            </span>
          </div>
        ) : (
          <div className="mt-3 flex flex-wrap gap-2">
            <button type="button" className={btn} disabled={busy !== null} onClick={() => void handleSyncQueue()}>
              Sync queue now
            </button>
            <button type="button" className={btn} disabled={busy !== null} onClick={() => void handleSyncPack()}>
              Sync master pack
            </button>
            <button type="button" className={btn} disabled={busy !== null} onClick={() => void handleExport()}>
              Export queue
            </button>
          </div>
        )}

        {entries.length === 0 ? (
          <p className="mt-3 text-sm text-slate-400">Queue is empty.</p>
        ) : (
          <ul className="mt-3 divide-y divide-slate-800">
            {entries.map((entry) => (
              <li key={entry.localId} className="flex flex-wrap items-center gap-2 py-2 text-sm">
                <StatusPill tone={STATUS_TONE[entry.status]}>{entry.status}</StatusPill>
                <span className="text-slate-200">
                  #{entry.deviceSequence} {entry.documentType}{' '}
                  {entry.invoiceNumber || entry.reference || ''} ·{' '}
                  {formatInr(entry.grandTotal)}
                </span>
                <span className="text-xs text-slate-400">
                  {new Date(entry.createdAt).toLocaleString('en-IN')}
                  {entry.serverSaleId ? ` · server ${entry.serverSaleId.slice(0, 8)}` : ''}
                  {entry.serverBusinessDate ? ` · business ${entry.serverBusinessDate}` : ''}
                  {entry.attempts ? ` · attempts ${entry.attempts}` : ''}
                </span>
                {entry.error ? (
                  <span className="w-full text-xs text-red-300">{entry.error}</span>
                ) : null}
                {entry.conflicts?.map((c) => (
                  <span key={c.conflictType} className="w-full text-xs text-amber-300">
                    {c.conflictType}: {c.detail}
                  </span>
                ))}
                {(entry.status === 'SYNCED'
                  || entry.status === 'FAILED'
                  || entry.status === 'CONFLICT') ? (
                  <button type="button" className={btn} onClick={() => void handleRemove(entry)}>
                    Clear
                  </button>
                ) : null}
              </li>
            ))}
          </ul>
        )}

        <div className="mt-3 flex flex-wrap items-center gap-2">
          <input className={input} placeholder="Manager name (to clear failed)" value={managerName} onChange={(e) => setManagerName(e.target.value)} />
          <input className={input} placeholder="Reason" value={managerReason} onChange={(e) => setManagerReason(e.target.value)} />
          <span className="text-xs text-slate-400">
            Failed/conflict entries clear only after export + manager override.
          </span>
        </div>

        <div className="mt-4 flex flex-wrap items-center gap-2 border-t border-slate-800 pt-3">
          <select
            className={input}
            value={docType}
            onChange={(e) => setDocType(e.target.value as 'RETURN' | 'COUNT')}
            aria-label="Offline document type"
          >
            <option value="RETURN">Offline return (capped)</option>
            <option value="COUNT">Stock count</option>
          </select>
          <input className={input} placeholder={docType === 'RETURN' ? 'Source sale id' : 'Reference (count id)'} value={docReference} onChange={(e) => setDocReference(e.target.value)} />
          <input className={input} placeholder="Value ₹" inputMode="decimal" value={docValue} onChange={(e) => setDocValue(e.target.value)} />
          {docType === 'RETURN' && (
            <textarea className={input} rows={2} value={docLines}
              onChange={(e) => setDocLines(e.target.value)}
              placeholder={'Scanned lines, one skuId:qty per line'}
              aria-label="Offline return lines" />
          )}
          <button type="button" className={btn} onClick={() => void handleCaptureDocument()}>
            Queue document
          </button>
        </div>

        {conflicts.length > 0 ? (
          <div className="mt-4 border-t border-slate-800 pt-3">
            <p className="text-sm font-semibold text-slate-200">
              Server conflicts needing a decision ({conflicts.length})
            </p>
            <p className="text-xs text-slate-400">
              Server wins for masters; the charged price on a bill never
              changes. Resolving executes the action — it is not a note.
            </p>
            <ul className="mt-2 divide-y divide-slate-800">
              {conflicts.map((conflict) => (
                <li key={conflict.id} className="py-2 text-sm">
                  <span className="font-semibold text-amber-300">
                    {conflict.conflictType ?? 'MANUAL'}
                  </span>{' '}
                  <span className="text-slate-300">{conflict.detail ?? ''}</span>
                  <span className="mt-1 flex flex-wrap gap-2">
                    <button type="button" className={btn} disabled={busy !== null} onClick={() => void handleResolve(conflict, 'ACCEPT_CHARGED_PRICE')}>
                      Accept charged price
                    </button>
                    <button type="button" className={btn} disabled={busy !== null} onClick={() => void handleResolve(conflict, 'ACCEPT_AS_LATE')}>
                      Accept as late
                    </button>
                    <button type="button" className={btn} disabled={busy !== null || !daySessionId} onClick={() => void handleResolve(conflict, 'REPOST_TO_SESSION')}>
                      Repost to open day
                    </button>
                    <button type="button" className={btn} disabled={busy !== null} onClick={() => void handleResolve(conflict, 'ACKNOWLEDGE')}>
                      Acknowledge
                    </button>
                  </span>
                </li>
              ))}
            </ul>
          </div>
        ) : null}
      </Dashlet>
    </div>
  );
}
