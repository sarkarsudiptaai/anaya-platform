'use client';

// Handheld hub (Slice 7, E6): one responsive screen for an enrolled
// HANDHELD (or any browser) — task inbox, price check, scan-to-register
// with store deduction, blind count, scan receive, pick, dispatch and
// the label queue. Every scan source (wedge / Bluetooth HID / camera /
// typed) feeds the same pipeline (lib/scanner.ts). Offline capture goes
// through the Slice 5 IndexedDB queue + ingestion; queued work is
// labelled queued-not-synced until the server acks it.
import { useCallback, useEffect, useRef, useState } from 'react';

import {
  allocateSequence,
  enqueueDraft,
  newOfflineDraft,
  notifyQueueChanged,
  type OfflineDocumentType,
} from '@/lib/offline-queue';
import {
  BLUETOOTH_NOTE,
  DuplicateGuard,
  WedgeDetector,
  cameraScanSupported,
  parseScan,
  scanFeedback,
  startCameraScan,
} from '@/lib/scanner';
import type { BarcodeLookup, HandheldTask, LabelPrintJob } from '@/lib/handheld-api';
import {
  cancelTaskAction,
  claimTaskAction,
  completeTaskAction,
  createTaskAction,
  createBatchAction,
  dispatchAction,
  labelFailedAction,
  labelPrintedAction,
  labelReprintAction,
  listLabelsAction,
  listTasksAction,
  lookupBarcodeAction,
  priceCheckAction,
  queueLabelAction,
  releaseTaskAction,
  scanDeductAction,
  scanPickAction,
} from './actions';
import { enrolDeviceAction } from '@/components/pos/actions';
import {
  loadDeviceIdentity, saveDeviceIdentity, type DeviceIdentity,
} from '@/lib/device-sync';
import { metaStore } from '@/lib/idb';
import { useFormDraft } from '@/lib/draft';

type Mode =
  | 'tasks' | 'price' | 'register' | 'count' | 'receive' | 'pick'
  | 'dispatch' | 'labels';

type ScannedLine = {
  skuId: string;
  skuCode: string;
  name: string;
  qty: number;
  batchLot: string | null;
  expiryDate: string | null;
  locationCode?: string | null;
  cartonCode?: string | null;
};

const MODES: { id: Mode; label: string }[] = [
  { id: 'tasks', label: 'Tasks' },
  { id: 'price', label: 'Price check' },
  { id: 'register', label: 'Register / deduct' },
  { id: 'count', label: 'Count' },
  { id: 'receive', label: 'Receive' },
  { id: 'pick', label: 'Pick' },
  { id: 'dispatch', label: 'Dispatch' },
  { id: 'labels', label: 'Labels' },
];

export default function HandheldHub({
  storeId,
  operatorName,
  initialTasks,
  initialLabels,
  loadError,
  permissions = [],
}: {
  storeId: string;
  operatorName: string;
  initialTasks: HandheldTask[];
  initialLabels: LabelPrintJob[];
  loadError: string | null;
  permissions?: string[];
}) {
  const canManageTasks = permissions.includes('pos.handheld.manage');
  const canPrintLabels = permissions.includes('pos.label.print');
  const [mode, setMode] = useState<Mode>('tasks');
  const [glove, setGlove] = useState(false);
  const [operator, setOperator] = useState(operatorName);
  // Slice B: device identity from IndexedDB enrolment (same identity the
  // offline till binds to), not a stray localStorage id. Legacy
  // localStorage id is honoured only until enrolment replaces it.
  const [identity, setIdentity] = useState<DeviceIdentity | null>(null);
  const [legacyDeviceId, setLegacyDeviceId] = useState<string | null>(null);
  const [enrol, setEnrol] = useState({ deviceCode: '', enrolmentCode: '' });
  useEffect(() => {
    void (async () => {
      try { setIdentity(await loadDeviceIdentity()); } catch { /* shown as not enrolled */ }
      try { setLegacyDeviceId(window.localStorage.getItem('anaya-device-id')); } catch { /* ignore */ }
    })();
  }, []);
  const deviceId = identity?.deviceId ?? legacyDeviceId;
  const [message, setMessage] = useState<string | null>(loadError);
  const [tasks, setTasks] = useState(initialTasks);
  const [labels, setLabels] = useState(initialLabels);
  const [lines, setLines] = useState<ScannedLine[]>([]);
  const [reference, setReference] = useState('');
  const [locationCode, setLocationCode] = useState('');
  const [cartonCode, setCartonCode] = useState('');
  const [draftRestored, setDraftRestored] = useState(false);
  const draftLoaded = useRef(false);
  // Draft persistence (IndexedDB meta store): scanned lines + references
  // survive a refresh mid-count/receive/pick. Cleared when lines empty
  // after submit/clear.
  useEffect(() => {
    void (async () => {
      try {
        const draft = await metaStore.get<{
          lines: ScannedLine[]; reference: string; locationCode: string; cartonCode: string; mode: Mode;
        }>('handheld-draft');
        if (draft && draft.lines.length > 0) {
          setLines(draft.lines); setReference(draft.reference);
          setLocationCode(draft.locationCode); setCartonCode(draft.cartonCode);
          setMode(draft.mode); setDraftRestored(true);
        }
      } catch { /* draft is best-effort */ }
      draftLoaded.current = true;
    })();
  }, []);
  useEffect(() => {
    if (!draftLoaded.current) return;
    void metaStore.put('handheld-draft', { lines, reference, locationCode, cartonCode, mode })
      .catch(() => { /* best-effort */ });
  }, [lines, reference, locationCode, cartonCode, mode]);
  const [taskForm, setTaskForm, clearTaskDraft] = useFormDraft('handheld-new-task',
    { taskType: 'COUNT', title: '', reference: '', expectedLines: '0' });
  const [labelScan, setLabelScan] = useState('');
  const [labelCopies, setLabelCopies] = useState('1');
  const [manualCode, setManualCode] = useState('');
  const [priceResult, setPriceResult] = useState<string | null>(null);
  const [cameraOn, setCameraOn] = useState(false);
  const videoRef = useRef<HTMLVideoElement | null>(null);
  const stopCameraRef = useRef<(() => void) | null>(null);
  const guardRef = useRef(new DuplicateGuard());
  const modeRef = useRef(mode);
  useEffect(() => {
    modeRef.current = mode;
  }, [mode]);

  const say = useCallback((text: string, ok = true) => {
    setMessage(text);
    scanFeedback(ok);
  }, []);

  const refreshTasks = useCallback(async () => {
    const result = await listTasksAction(storeId);
    if (result.ok && result.data) setTasks(result.data);
    else if (result.error) setMessage(result.error);
  }, [storeId]);

  const refreshLabels = useCallback(async () => {
    const result = await listLabelsAction(storeId);
    if (result.ok && result.data) setLabels(result.data);
    else if (result.error) setMessage(result.error);
  }, [storeId]);

  const enqueueOffline = useCallback(
    async (documentType: OfflineDocumentType, ref: string | null) => {
      if (lines.length === 0) {
        say('Scan at least one product first.', false);
        return;
      }
      const sequence = await allocateSequence();
      const draft = newOfflineDraft({
        documentType,
        deviceSequence: sequence,
        deviceId,
        invoiceNumber: '',
        idempotencyKey: `hh-${documentType.toLowerCase()}-${sequence}-${Date.now()}`,
        storeId,
        tillId: deviceId ?? 'handheld',
        daySessionId: null,
        reference: ref,
        lines: lines.map((l) => ({
          skuId: l.skuId,
          qty: l.qty,
          unitPrice: 0,
          discount: 0,
          taxRate: 0,
          batchId: null,
          locationId: null,
          cartonCode: l.cartonCode ?? null,
        })),
        payments: [],
        grandTotal: 0,
      });
      await enqueueDraft(draft);
      notifyQueueChanged();
      setLines([]);
      say(
        `${documentType} queued on this device (sequence ${sequence}) — not synced yet. It posts when ingestion acks it.`,
      );
    },
    [deviceId, lines, say, storeId],
  );

  const handleScan = useCallback(
    async (rawCode: string) => {
      const parsed = parseScan(rawCode);
      if (!guardRef.current.accept(rawCode)) return;
      const currentMode = modeRef.current;
      const lookup = await lookupBarcodeAction(parsed.lookupCode);
      if (!lookup.ok || !lookup.data) {
        say(
          lookup.unreachable
            ? 'Server unreachable — barcode cannot be resolved online. Keep scanning into Count/Receive only if the SKU is already known on this device; otherwise wait for connection.'
            : `Unknown barcode ${rawCode}. Ask a manager to register it in Catalog (barcode register) — do not guess the product.`,
          false,
        );
        return;
      }
      const found: BarcodeLookup = lookup.data;
      const qty =
        parsed.quantity ??
        found.quantity ??
        found.qtyMultiplier ??
        1;
      if (currentMode === 'labels') {
        // Label-from-scan: resolve the product, queue a shelf-edge label
        // carrying its identity (printer rendering stays vendor config).
        const copies = Math.max(1, Number(labelCopies) || 1);
        const r = await queueLabelAction({
          storeId, deviceId, template: 'SHELF_EDGE',
          payload: JSON.stringify({
            skuId: found.sku.id, skuCode: found.sku.skuCode, name: found.sku.name,
            barcode: found.sku.barcode ?? rawCode, pluCode: found.sku.pluCode,
            hsnCode: found.sku.hsnCode,
          }),
          copies,
        });
        say(r.ok
          ? `Label queued for ${found.sku.name} (${found.sku.skuCode}) × ${copies}. Mark printed only after it prints.`
          : r.error ?? 'Label queue failed.', r.ok);
        void refreshLabels();
        return;
      }
      if (currentMode === 'price') {
        const result = await priceCheckAction(found.sku.id, storeId);
        if (result.ok && result.data) {
          const p = result.data.price;
          setPriceResult(
            `${p.name ?? found.sku.name} (${p.skuCode ?? found.sku.skuCode}) — MRP ₹${p.mrp ?? '—'}, selling ₹${p.sellingPrice ?? '—'}, ${p.sellability}, available here: ${result.data.availableHere ?? 'unknown (Inventory unreachable)'}${parsed.batchLot ? `, batch ${parsed.batchLot}` : ''}${parsed.expiryDate ?? found.gs1ExpiryDate ? `, expiry ${parsed.expiryDate ?? found.gs1ExpiryDate}` : ''}. Price check only — nothing added to a bill.`,
          );
          say('Price check done.');
        } else {
          say(result.error ?? 'Price check failed.', false);
        }
        return;
      }
      if (currentMode === 'register') {
        const result = await scanDeductAction({
          skuId: found.sku.id,
          storeId,
          qty,
          idempotencyKey: `hh-register-${found.sku.id}-${Date.now()}`,
          deviceId,
        });
        if (result.ok && result.data) {
          say(
            `Registered ${found.sku.name} × ${qty} and deducted from this store. Available now: ${result.data.availableQty}.`,
          );
        } else if (result.unreachable) {
          setLines((prev) => [
            ...prev,
            {
              skuId: found.sku.id,
              skuCode: found.sku.skuCode,
              name: found.sku.name,
              qty,
              batchLot: parsed.batchLot ?? found.gs1BatchLot,
              expiryDate: parsed.expiryDate ?? found.gs1ExpiryDate,
            },
          ]);
          say(
            'Server unreachable — scan held below. Queue it as SCAN_DEDUCT; deduction posts on sync and oversell becomes an exception, never negative stock.',
            false,
          );
        } else {
          say(result.error ?? 'Deduction refused.', false);
        }
        return;
      }
      if (currentMode === 'pick') {
        if (!reference.trim()) {
          say('Enter the pick id first, scan the location, then the product.', false);
          return;
        }
        if (!locationCode.trim()) {
          say('Scan/enter the location code before the product.', false);
          return;
        }
        const result = await scanPickAction({
          pickId: reference.trim(),
          skuId: found.sku.id,
          qty,
          locationCode: locationCode.trim(),
          cartonCode: cartonCode.trim() || null,
          expectedSkuId: null,
          qtyOrdered: null,
        });
        if (result.ok && result.data) {
          say(
            `Picked ${found.sku.name} — line total ${result.data.line.qtyPicked}${result.data.shortPickPrompt ? `. ${result.data.shortPickPrompt}` : ''}`,
          );
        } else {
          say(result.error ?? 'Pick scan refused.', false);
        }
        return;
      }
      // count / receive / dispatch accumulate continuous scans.
      setLines((prev) => {
        const existing = prev.find(
          (l) => l.skuId === found.sku.id && l.batchLot === (parsed.batchLot ?? found.gs1BatchLot),
        );
        if (existing) {
          return prev.map((l) =>
            l === existing ? { ...l, qty: l.qty + qty } : l,
          );
        }
        return [
          ...prev,
          {
            skuId: found.sku.id,
            skuCode: found.sku.skuCode,
            name: found.sku.name,
            qty,
            batchLot: parsed.batchLot ?? found.gs1BatchLot,
            expiryDate: parsed.expiryDate ?? found.gs1ExpiryDate,
            cartonCode: cartonCode.trim() || null,
          },
        ];
      });
      say(`Scanned ${found.sku.name} × ${qty}.`);
    },
    [cartonCode, deviceId, labelCopies, locationCode, reference, refreshLabels, say, storeId],
  );

  // Wedge / Bluetooth HID: window-level, not focus-dependent.
  useEffect(() => {
    const wedge = new WedgeDetector((code) => void handleScan(code));
    const onKey = (event: KeyboardEvent) => {
      const target = event.target as HTMLElement | null;
      const typing =
        target &&
        (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA');
      // Still capture wedge bursts while typing in the manual field is
      // handled by Enter there; elsewhere the wedge owns rapid bursts.
      if (typing && target?.dataset.scanManual !== 'true') return;
      if (wedge.feed(event.key)) event.preventDefault();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [handleScan]);

  const toggleCamera = async () => {
    if (cameraOn) {
      stopCameraRef.current?.();
      stopCameraRef.current = null;
      setCameraOn(false);
      return;
    }
    if (!videoRef.current) return;
    try {
      stopCameraRef.current = await startCameraScan(videoRef.current, (code) =>
        void handleScan(code),
      );
      setCameraOn(true);
    } catch (error) {
      say(error instanceof Error ? error.message : 'Camera unavailable.', false);
    }
  };

  const big = glove ? 'min-h-16 text-lg' : 'min-h-11 text-sm';
  const btn = `rounded-lg border border-slate-600 bg-slate-800 px-4 py-2 font-semibold text-slate-100 ${big}`;
  const input = `w-full rounded-lg border border-slate-600 bg-slate-900 px-3 py-2 text-slate-100 ${big}`;

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2 text-sm text-slate-300">
        <span>
          Store <strong className="text-slate-100">{storeId}</strong> · Device{' '}
          <strong className="text-slate-100">
            {identity
              ? `${identity.deviceCode} (${identity.deviceType}, enrolled ${new Date(identity.enrolledAt).toLocaleDateString('en-IN')})`
              : legacyDeviceId
                ? `${legacyDeviceId} (legacy id — enrol below to bind identity)`
                : 'not enrolled on this browser'}
          </strong>
          {draftRestored ? ' · scan draft restored' : ''}
        </span>
        <label className="flex items-center gap-1">
          Operator
          <input
            aria-label="Operator name for shared-device attribution"
            className="rounded border border-slate-600 bg-slate-900 px-2 py-1"
            value={operator}
            onChange={(e) => setOperator(e.target.value)}
          />
        </label>
        <span className="text-xs text-slate-500">
          Operator name is attribution on a shared device, not a sign-in.
        </span>
        <button type="button" className={btn} onClick={() => setGlove((g) => !g)}>
          Glove mode {glove ? 'on' : 'off'}
        </button>
      </div>

      {!identity ? (
        <form className="flex flex-wrap items-end gap-2 rounded-lg border border-slate-700 px-4 py-3"
          onSubmit={async (e) => {
            e.preventDefault();
            const result = await enrolDeviceAction({
              deviceCode: enrol.deviceCode.trim(),
              enrolmentCode: enrol.enrolmentCode.trim(),
            });
            if (!result.ok) { say(result.error, false); return; }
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
            setEnrol({ deviceCode: '', enrolmentCode: '' });
            say(`This browser is enrolled as ${enrolled.deviceCode}. Tasks and labels now bind to it.`);
          }}>
          <label className="text-sm">Device code
            <input className={input} value={enrol.deviceCode}
              onChange={(e) => setEnrol({ ...enrol, deviceCode: e.target.value })} required />
          </label>
          <label className="text-sm">One-time enrolment code
            <input className={input} value={enrol.enrolmentCode}
              onChange={(e) => setEnrol({ ...enrol, enrolmentCode: e.target.value })} required />
          </label>
          <button type="submit" className={btn}>Enrol this handheld</button>
          <span className="text-xs text-slate-500">
            Create the device in Tills &amp; devices to get the one-time code.
            Identity is stored in IndexedDB on this browser.
          </span>
        </form>
      ) : null}

      <nav aria-label="Handheld tasks" className="flex flex-wrap gap-2">
        {MODES.map((m) => (
          <button
            key={m.id}
            type="button"
            aria-pressed={mode === m.id}
            className={`${btn} ${mode === m.id ? 'border-emerald-400 bg-emerald-500/20' : ''}`}
            onClick={() => setMode(m.id)}
          >
            {m.label}
          </button>
        ))}
      </nav>

      {message ? (
        <p role="status" className="rounded-lg border border-slate-600 bg-slate-800/60 px-4 py-3 text-sm text-slate-100">
          {message}
        </p>
      ) : null}

      {(mode === 'receive' || mode === 'pick' || mode === 'dispatch' || mode === 'count') && (
        <div className="grid gap-2 sm:grid-cols-3">
          <input
            aria-label="Reference id"
            className={input}
            placeholder={
              mode === 'receive'
                ? 'Purchase order id'
                : mode === 'pick'
                  ? 'Pick id'
                  : mode === 'dispatch'
                    ? 'Transfer id'
                    : 'Cycle count id (optional)'
            }
            value={reference}
            onChange={(e) => setReference(e.target.value)}
          />
          {mode === 'pick' ? (
            <input
              aria-label="Location code"
              className={input}
              placeholder="Location code (scan first)"
              value={locationCode}
              onChange={(e) => setLocationCode(e.target.value)}
            />
          ) : null}
          {(mode === 'pick' || mode === 'dispatch') && (
            <input
              aria-label="Carton or tote code"
              className={input}
              placeholder="Carton / tote code"
              value={cartonCode}
              onChange={(e) => setCartonCode(e.target.value)}
            />
          )}
        </div>
      )}

      {mode !== 'tasks' ? (
        <div className="space-y-2">
          <div className="flex flex-wrap gap-2">
            <input
              data-scan-manual="true"
              aria-label="Scan or type barcode"
              className={`${input} max-w-md`}
              placeholder="Scan barcode (wedge / Bluetooth HID / camera) or type + Enter"
              value={manualCode}
              onChange={(e) => setManualCode(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter' && manualCode.trim()) {
                  void handleScan(manualCode.trim());
                  setManualCode('');
                }
              }}
            />
            <button type="button" className={btn} onClick={() => void toggleCamera()}>
              {cameraOn ? 'Stop camera' : 'Camera scan'}
            </button>
          </div>
          <video
            ref={videoRef}
            playsInline
            muted
            className={cameraOn ? 'w-full max-w-md rounded-lg border border-slate-600' : 'hidden'}
          />
          <p className="text-xs text-slate-500">
            {cameraScanSupported()
              ? 'Camera scanning uses BarcodeDetector where available. '
              : 'Camera BarcodeDetector is not available in this browser — wedge/manual still work. '}
            {BLUETOOTH_NOTE}
          </p>
        </div>
      ) : null}

      {mode === 'price' && priceResult ? (
        <p className="rounded-lg border border-emerald-600 bg-emerald-500/10 px-4 py-3 text-base text-emerald-100">
          {priceResult}
        </p>
      ) : null}

      {lines.length > 0 ? (
        <div className="overflow-x-auto">
          <table className="w-full text-left text-sm">
            <thead>
              <tr className="border-b border-slate-700 text-slate-400">
                <th className="py-2 pr-3">Product</th>
                <th className="py-2 pr-3">Qty (base units)</th>
                <th className="py-2 pr-3">Batch / expiry</th>
                <th className="py-2">Adjust</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((line, index) => (
                <tr key={`${line.skuId}-${index}`} className="border-b border-slate-800">
                  <td className="py-2 pr-3">{line.name} ({line.skuCode})</td>
                  <td className="py-2 pr-3">{line.qty}</td>
                  <td className="py-2 pr-3">
                    {line.batchLot ?? '—'}{line.expiryDate ? ` · ${line.expiryDate}` : ''}
                    {line.batchLot && mode === 'receive' ? (
                      <button
                        type="button"
                        className="ml-2 underline"
                        onClick={async () => {
                          const result = await createBatchAction({
                            skuId: line.skuId,
                            batchCode: line.batchLot!,
                            expiryDate: line.expiryDate,
                          });
                          say(
                            result.ok
                              ? `Batch ${line.batchLot} created for traceability.`
                              : result.error ?? 'Batch create failed.',
                            result.ok,
                          );
                        }}
                      >
                        Create batch
                      </button>
                    ) : null}
                  </td>
                  <td className="py-2">
                    <button type="button" className={btn} aria-label="Decrease quantity"
                      onClick={() => setLines((prev) => prev.map((l, i) => i === index ? { ...l, qty: Math.max(0, l.qty - 1) } : l))}>−</button>{' '}
                    <button type="button" className={btn} aria-label="Increase quantity"
                      onClick={() => setLines((prev) => prev.map((l, i) => i === index ? { ...l, qty: l.qty + 1 } : l))}>+</button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {mode === 'count' ? (
            <p className="mt-2 text-sm text-slate-400">
              Blind count: expected quantity is not shown. Variance and recount prompts appear after submission for manager review; stock is not auto-posted.
            </p>
          ) : null}
          <div className="mt-3 flex flex-wrap gap-2">
            {mode === 'count' ? (
              <button type="button" className={btn} onClick={() => void enqueueOffline('COUNT', reference.trim() || null)}>
                Submit count (queues offline-safe)
              </button>
            ) : null}
            {mode === 'receive' ? (
              <button type="button" className={btn} onClick={() => void enqueueOffline('RECEIVE_DRAFT', reference.trim() || null)}>
                Submit receive draft for QC
              </button>
            ) : null}
            {mode === 'register' ? (
              <button type="button" className={btn} onClick={() => void enqueueOffline('SCAN_DEDUCT', null)}>
                Queue deduction (offline)
              </button>
            ) : null}
            {mode === 'dispatch' ? (
              <button
                type="button"
                className={btn}
                onClick={async () => {
                  if (!reference.trim()) { say('Enter the transfer id first.', false); return; }
                  const result = await dispatchAction({
                    transferId: reference.trim(),
                    scannedLines: lines.map((l) => ({ skuId: l.skuId, qty: l.qty })),
                  });
                  if (result.ok) { setLines([]); say('Dispatched against the scanned manifest.'); }
                  else say(result.error ?? 'Dispatch refused — manifest must match exactly.', false);
                }}
              >
                Dispatch against scanned manifest
              </button>
            ) : null}
            <button type="button" className={btn} onClick={() => setLines([])}>Clear scans</button>
          </div>
        </div>
      ) : null}

      {mode === 'tasks' ? (
        <div className="space-y-2">
          <button type="button" className={btn} onClick={() => void refreshTasks()}>Refresh tasks</button>
          {canManageTasks ? (
            <form className="grid gap-2 rounded-lg border border-slate-700 px-4 py-3 sm:grid-cols-4"
              onSubmit={async (e) => {
                e.preventDefault();
                const r = await createTaskAction({
                  storeId, deviceId, taskType: taskForm.taskType,
                  title: taskForm.title.trim(),
                  reference: taskForm.reference.trim() || null,
                  expectedLines: Math.max(0, Number(taskForm.expectedLines) || 0),
                });
                say(r.ok ? 'Task created.' : r.error ?? 'Task create refused.', r.ok);
                if (r.ok) { clearTaskDraft(); setTaskForm({ taskType: 'COUNT', title: '', reference: '', expectedLines: '0' }); }
                void refreshTasks();
              }}>
              <label className="text-sm">Task type
                <select className={input} value={taskForm.taskType}
                  onChange={(e) => setTaskForm({ ...taskForm, taskType: e.target.value })}>
                  <option value="COUNT">COUNT</option><option value="RECEIVE">RECEIVE</option>
                  <option value="PICK">PICK</option><option value="DISPATCH">DISPATCH</option>
                  <option value="PRICE_CHECK">PRICE_CHECK</option><option value="LABEL">LABEL</option>
                </select>
              </label>
              <label className="text-sm">Title
                <input className={input} value={taskForm.title} required
                  onChange={(e) => setTaskForm({ ...taskForm, title: e.target.value })} />
              </label>
              <label className="text-sm">Reference
                <input className={input} value={taskForm.reference}
                  onChange={(e) => setTaskForm({ ...taskForm, reference: e.target.value })} />
              </label>
              <label className="text-sm">Expected lines
                <input type="number" min={0} className={input} value={taskForm.expectedLines}
                  onChange={(e) => setTaskForm({ ...taskForm, expectedLines: e.target.value })} />
              </label>
              <button type="submit" className={btn}>Create task</button>
            </form>
          ) : (
            <p className="text-sm text-slate-400">Creating/cancelling tasks needs pos.handheld.manage — you can claim, release and complete.</p>
          )}
          {tasks.length === 0 ? (
            <p className="text-sm text-slate-400">No handheld tasks for this store. Tasks are assigned per device/operator (receive/count/pick/dispatch/price-check/label).</p>
          ) : (
            <ul className="space-y-2">
              {tasks.map((task) => (
                <li key={task.id} className="rounded-lg border border-slate-700 px-4 py-3 text-sm">
                  <strong>{task.title}</strong> · {task.taskType} · {task.status}
                  {task.reference ? ` · ref ${task.reference}` : ''} · scanned {task.scannedLines}/{task.expectedLines} lines, qty {task.scannedQty}
                  <span className="ml-3 inline-flex gap-2">
                    {task.status === 'OPEN' ? (
                      <button type="button" className={btn} onClick={async () => {
                        const r = await claimTaskAction(task.id, deviceId);
                        say(r.ok ? `Claimed by ${operator}.` : r.error ?? 'Claim refused.', r.ok);
                        void refreshTasks();
                      }}>Claim</button>
                    ) : null}
                    {task.status === 'CLAIMED' ? (
                      <>
                        <button type="button" className={btn} onClick={async () => {
                          const r = await completeTaskAction(task.id, `completed by ${operator}`);
                          say(r.ok ? 'Task completed.' : r.error ?? 'Complete refused.', r.ok);
                          void refreshTasks();
                        }}>Complete</button>
                        <button type="button" className={btn} onClick={async () => {
                          const r = await releaseTaskAction(task.id, `released by ${operator}`);
                          say(r.ok ? 'Task released back to the inbox.' : r.error ?? 'Release refused.', r.ok);
                          void refreshTasks();
                        }}>Release</button>
                      </>
                    ) : null}
                    {canManageTasks && (task.status === 'OPEN' || task.status === 'CLAIMED') ? (
                      <button type="button" className={btn} onClick={async () => {
                        if (!window.confirm(`Cancel task “${task.title}”?`)) return;
                        const r = await cancelTaskAction(task.id, `cancelled by ${operator}`);
                        say(r.ok ? 'Task cancelled.' : r.error ?? 'Cancel refused.', r.ok);
                        void refreshTasks();
                      }}>Cancel task</button>
                    ) : null}
                  </span>
                </li>
              ))}
            </ul>
          )}
        </div>
      ) : null}

      {mode === 'labels' ? (
        <div className="space-y-3">
          <div className="flex flex-wrap items-end gap-2">
            <label className="text-sm">Scan / type barcode for a label
              <input data-scan-manual="true" className={input} value={labelScan}
                placeholder="Scan product barcode + Enter"
                onChange={(e) => setLabelScan(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && labelScan.trim()) {
                    void handleScan(labelScan.trim());
                    setLabelScan('');
                  }
                }} />
            </label>
            <label className="text-sm">Copies
              <input type="number" min={1} className={input} value={labelCopies}
                onChange={(e) => setLabelCopies(e.target.value)} />
            </label>
            {!canPrintLabels ? <span className="text-sm text-amber-200">Queueing labels needs pos.label.print.</span> : null}
          </div>
          <div className="flex flex-wrap gap-2">
            <button type="button" className={btn} onClick={() => void refreshLabels()}>Refresh label queue</button>
            <button type="button" className={btn} onClick={async () => {
              const r = await queueLabelAction({
                storeId, deviceId, template: 'SHELF_EDGE',
                payload: JSON.stringify({ test: true, storeId, at: new Date().toISOString() }),
                copies: 1,
              });
              say(r.ok ? 'Test label queued. Print it, then mark printed — the queue never assumes a printer worked.' : r.error ?? 'Queue failed.', r.ok);
              void refreshLabels();
            }}>Queue test label</button>
            <button type="button" className={btn} onClick={() => window.print()}>
              Browser print fallback
            </button>
          </div>
          <p className="text-xs text-slate-500">
            Placeholder printer abstraction: jobs carry template + payload (ZPL/ESC-POS rendering is vendor config, not invented here). Thermal/Bluetooth hardware proof is still owed on a real printer.
          </p>
          {labels.length === 0 ? (
            <p className="text-sm text-slate-400">No label jobs queued for this store.</p>
          ) : (
            <ul className="space-y-2">
              {labels.map((job) => (
                <li key={job.id} className="rounded-lg border border-slate-700 px-4 py-3 text-sm">
                  <strong>{job.template}</strong> · {job.status} · copies {job.copies}
                  {job.reprintOfJobId ? ' · reprint' : ''}
                  {job.failureReason ? ` · ${job.failureReason}` : ''}
                  <span className="ml-3 inline-flex flex-wrap gap-2">
                    {job.status === 'QUEUED' ? (
                      <>
                        <button type="button" className={btn} onClick={async () => {
                          const r = await labelPrintedAction(job.id);
                          say(r.ok ? 'Marked printed.' : r.error ?? 'Failed.', r.ok);
                          void refreshLabels();
                        }}>Mark printed</button>
                        <button type="button" className={btn} onClick={async () => {
                          const r = await labelFailedAction(job.id, 'printer error reported by operator');
                          say(r.ok ? 'Marked failed.' : r.error ?? 'Failed.', r.ok);
                          void refreshLabels();
                        }}>Mark failed</button>
                      </>
                    ) : null}
                    <button type="button" className={btn} onClick={async () => {
                      const r = await labelReprintAction(job.id);
                      say(r.ok ? 'Reprint queued (linked to original).' : r.error ?? 'Reprint failed.', r.ok);
                      void refreshLabels();
                    }}>Reprint</button>
                  </span>
                </li>
              ))}
            </ul>
          )}
        </div>
      ) : null}
    </div>
  );
}
