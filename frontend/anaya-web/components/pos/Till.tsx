// The till — interactive POS screen (day step 2). Client component: search
// input, line editing, payment panel. All mutations go through Server
// Actions (components/pos/actions.ts), so the token never reaches the
// browser. Totals shown here come from the server state (the API derives
// them); this component never types a total.
//
// Wording and figures follow day/sell.html: "Scan or pick the goods, take
// the payment, hand over the bill." Colgate ₹99 · Toor Dal ₹165 · Amul
// Milk ₹66, one of each is the ₹330 bill. Slice 10 Part B: customer
// linking by mobile (phone-first identity), points/udhaar/coupon
// tenders, walk-in one tap; offline attach from the device pack.
'use client';

import { useEffect, useRef, useState, useTransition } from 'react';

import Dashlet from '@/components/ui/Dashlet';
import StatusPill from '@/components/ui/StatusPill';
import type { DaySession, Sale } from '@/lib/api';
import { newInvoiceNumber } from '@/lib/invoice';
import { type Batch, type SaleLine, type SalePayment } from '@/lib/pos-api';
import {
  allocateSequence,
  enqueueDraft,
  loadQueue,
  migrateLegacyQueue,
  newOfflineDraft,
} from '@/lib/offline-queue';
import {
  loadPackEntries,
  loadPackMeta,
  packAgeLabel,
  packCustomers as derivePackCustomers,
  packProducts,
  searchPackProducts,
  type PackCustomer,
  type PackMeta,
  type PackProduct,
} from '@/lib/master-pack';
import {
  creditWithinLimit, maxRedeemablePoints, pointsTenderReference,
  pointsValueRupees, requiresCustomer, udhaarAvailable,
} from '@/lib/customer-shared';
import CustomerPicker, { type AttachedCustomer } from './CustomerPicker';
import {
  checkOfflinePolicy,
  loadDeviceIdentity,
  type DeviceIdentity,
} from '@/lib/device-sync';
import {
  addLine,
  addPayment,
  capturePaymentAction,
  cashMovementAction,
  closeShiftAction,
  holdSaleAction,
  listDraftSalesAction,
  listHeldSalesAction,
  failPaymentAction,
  removePaymentAction,
  resumeDraftSaleAction,
  openShiftAction,
  recallSaleAction,
  completeSaleAction,
  listBatchesAction,
  removeLine,
  replaceLine,
  resolveBarcodeAction,
  searchProductsAction,
  startSale,
  validateCouponAction,
  voidSaleAction,
  type ProductHit,
  type TillMode,
} from './actions';
import { changeDue, formatInr, lineTaxPaise, lineTotalPaise, paidTotal, saleTotals } from './totals';

/** The exact message the till actions return when the gateway is unreachable. */
const UNREACHABLE = 'Could not reach the Anaya services.';

const PAYMENT_METHODS = ['CASH', 'UPI', 'CARD', 'VOUCHER', 'CREDIT', 'POINTS', 'COUPON'] as const;
type PaymentMethod = (typeof PAYMENT_METHODS)[number];

const METHOD_LABELS: Record<PaymentMethod, string> = {
  CASH: 'Cash',
  UPI: 'UPI',
  CARD: 'Card',
  VOUCHER: 'Voucher',
  CREDIT: 'Udhaar',
  POINTS: 'Points',
  COUPON: 'Coupon',
};

const VOID_REASONS = [
  { code: 'CUSTOMER_LEFT', label: 'Customer left' },
  { code: 'WRONG_ITEM', label: 'Wrong item' },
  { code: 'DAMAGED_GOODS', label: 'Damaged goods' },
  { code: 'OTHER', label: 'Other' },
];

export type TillProps = {
  mode: TillMode;
  session: DaySession;
  billsToday: Sale[];
  /** User id (live, from the token) or the demo cashier's name. */
  currentUser: string;
  /** Store + till labels from the store directory — never hardcoded. */
  storeLabel: string;
  tillLabel: string;
};

type Receipt = {
  sale: Sale;
  lines: SaleLine[];
  payments: SalePayment[];
};

const inputClass =
  'w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btnPrimary =
  'rounded-lg bg-teal-500 px-4 py-2.5 font-semibold text-[#0b1220] hover:bg-teal-400 disabled:cursor-not-allowed disabled:opacity-40';
const btnSecondary =
  'rounded-lg border border-teal-500/60 px-4 py-2 font-medium text-teal-300 hover:bg-teal-500/10 disabled:cursor-not-allowed disabled:opacity-40';

function shortId(id: string): string {
  return id.length > 8 ? `${id.slice(0, 8)}…` : id;
}

export default function Till({ mode, session, billsToday, currentUser, storeLabel, tillLabel }: TillProps) {
  const [sale, setSale] = useState<Sale | null>(null);
  const [lines, setLines] = useState<SaleLine[]>([]);
  const [payments, setPayments] = useState<SalePayment[]>([]);
  const [bills, setBills] = useState<Sale[]>(billsToday);
  const [names, setNames] = useState<Record<string, string>>({});
  const [receipt, setReceipt] = useState<Receipt | null>(null);
  const [query, setQuery] = useState('');
  const [hits, setHits] = useState<ProductHit[]>([]);
  const [searching, setSearching] = useState(false);
  const [scanCode, setScanCode] = useState('');
  const [method, setMethod] = useState<PaymentMethod>('CASH');
  const [payAmount, setPayAmount] = useState('');
  const [payReference, setPayReference] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [voiding, setVoiding] = useState<Sale | null>(null);
  const [voidReason, setVoidReason] = useState(VOID_REASONS[0].code);
  const [voidApprover, setVoidApprover] = useState('');
  const [captureArmed, setCaptureArmed] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();
  const searchTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const scanInput = useRef<HTMLInputElement | null>(null);
  // Live batches per SKU, for the batch picker on a sale line. Fetched
  // once per SKU per sale; demo mode has no batches, so it stays empty.
  const [batchesBySku, setBatchesBySku] = useState<Record<string, Batch[]>>({});
  const batchesRequested = useRef<Set<string>>(new Set());
  // Offline selling: the sale is built in the browser from the products
  // this till has seen (last price shown, cashier confirms it), then
  // queued in the outbox and synced when the connection is back.
  const [offline, setOffline] = useState(false);
  const [offlineOffer, setOfflineOffer] = useState(false);
  const [queuedNote, setQueuedNote] = useState<string | null>(null);
  const [packCatalogue, setPackCatalogue] = useState<PackProduct[]>([]);
  const [packCustomerRows, setPackCustomerRows] = useState<PackCustomer[]>([]);
  const [attachedCustomer, setAttachedCustomer] =
    useState<AttachedCustomer | null>(null);
  const [pointsToRedeem, setPointsToRedeem] = useState('');
  const [creditDueDate, setCreditDueDate] = useState('');
  const [packMeta, setPackMeta] = useState<PackMeta | null>(null);
  const [identity, setIdentity] = useState<DeviceIdentity | null>(null);
  const [policyMessages, setPolicyMessages] = useState<string[]>([]);
  const [overrideName, setOverrideName] = useState('');
  const [overrideReason, setOverrideReason] = useState('');
  const [demoAck, setDemoAck] = useState(false);
  const [queueing, setQueueing] = useState(false);
  // Slice 6 lifecycle: shift, hold/recall, drawer movements.
  const [shiftId, setShiftId] = useState<string | null>(null);
  const [heldSales, setHeldSales] = useState<Sale[]>([]);
  const [draftSales, setDraftSales] = useState<Sale[]>([]);
  const [holdCode, setHoldCode] = useState('');
  const [movementType, setMovementType] = useState('PAID_OUT');
  const [movementAmount, setMovementAmount] = useState('');
  const [movementReason, setMovementReason] = useState('');
  const [lifecycleNote, setLifecycleNote] = useState<string | null>(null);

  const paid = paidTotal(payments);
  const grandTotal = sale?.grandTotal ?? 0;
  const remaining = Math.max(0, grandTotal - paid);
  const canComplete =
    sale !== null &&
    sale.status === 'DRAFT' &&
    lines.length > 0 &&
    paid >= grandTotal &&
    grandTotal > 0;

  function applyState(state: {
    sale: Sale;
    lines: SaleLine[];
    payments: SalePayment[];
  }): void {
    setSale(state.sale);
    setLines(state.lines);
    setPayments(state.payments);
  }

  function run<T extends { ok: boolean; error?: string }>(
    work: () => Promise<T>,
    onOk: (result: T) => void,
  ): void {
    setError(null);
    startTransition(async () => {
      const result = await work();
      if (!result.ok) {
        setError(result.error ?? 'Something went wrong.');
        if (result.error === UNREACHABLE) setOfflineOffer(true);
        return;
      }
      onOk(result);
    });
  }

  // Offline catalogue = the master pack stored on this device (Slice 5),
  // plus the enrolled device identity offline documents bind to.
  useEffect(() => {
    void (async () => {
      try {
        await migrateLegacyQueue();
        const [meta, device] = await Promise.all([
          loadPackMeta(),
          loadDeviceIdentity(),
        ]);
        setPackMeta(meta);
        setIdentity(device);
        if (meta) {
          const entries = await loadPackEntries();
          setPackCatalogue(
            packProducts(entries, session.storeId, meta.effectivePriceListId),
          );
          setPackCustomerRows(derivePackCustomers(entries));
        }
      } catch (e) {
        setError(
          e instanceof Error
            ? `Offline storage error: ${e.message}`
            : 'Offline storage error.',
        );
      }
    })();
  }, [session.storeId]);

  /** Re-derive an offline sale's totals from its lines (never typed). */
  function retotalOffline(nextLines: SaleLine[], base: Sale): Sale {
    const totals = saleTotals(nextLines);
    return {
      ...base,
      subtotal: totals.subtotal,
      discountTotal: totals.discountTotal,
      taxTotal: totals.taxTotal,
      grandTotal: totals.grandTotal,
      updatedAt: new Date().toISOString(),
    };
  }

  function offlineSaleSkeleton(invoiceNumber: string, idempotencyKey: string): Sale {
    return {
      id: `offline-${idempotencyKey}`,
      invoiceNumber,
      storeId: session.storeId,
      tillId: session.tillId,
      daySessionId: session.id,
      customerId: null,
      status: 'DRAFT',
      subtotal: 0,
      discountTotal: 0,
      taxTotal: 0,
      grandTotal: 0,
      offlineCreated: true,
      syncedAt: null,
      idempotencyKey,
      createdAt: new Date().toISOString(),
      updatedAt: new Date().toISOString(),
      version: 1,
    };
  }

  function handleStartOfflineSale(): void {
    const invoiceNumber = newInvoiceNumber();
    const idempotencyKey = crypto.randomUUID();
    setSale(offlineSaleSkeleton(invoiceNumber, idempotencyKey));
    setLines([]);
    setPayments([]);
    setReceipt(null);
    setOffline(true);
    setOfflineOffer(false);
    setError(null);
    setQueuedNote(null);
  }

  /**
   * Queue the current sale durably (S-E4.1/S-E4.4): bounded-authority
   * policy first (manager override recorded when it blocks), then the
   * IndexedDB write is CONFIRMED before the sale leaves the screen. A
   * storage failure keeps the sale intact and alarms — never silent.
   */
  async function queueCurrentSale(): Promise<void> {
    if (!sale || queueing) return;
    if (mode === 'live' && !identity) {
      setError(
        'This browser is not an enrolled device — enrol it in the Offline queue panel before selling offline.',
      );
      return;
    }
    setQueueing(true);
    setError(null);
    try {
      const entries = await loadQueue();
      const verdict = checkOfflinePolicy({
        saleValue: sale.grandTotal,
        entries,
        packMeta,
      });
      setPolicyMessages(verdict.level === 'ok' ? [] : verdict.messages);
      const hasOverride =
        overrideName.trim().length > 0 && overrideReason.trim().length > 0;
      if (verdict.level === 'block' && !hasOverride) {
        setError(
          `Offline limit reached: ${verdict.messages.join(' ')} A manager override (name + reason below) is required.`,
        );
        return;
      }
      const sequence = await allocateSequence();
      const draft = newOfflineDraft({
        deviceSequence: sequence,
        deviceId: identity?.deviceId ?? null,
        invoiceNumber: sale.invoiceNumber,
        idempotencyKey: sale.idempotencyKey,
        storeId: sale.storeId,
        tillId: sale.tillId,
        daySessionId: sale.daySessionId,
        customerId: attachedCustomer?.customerId ?? sale.customerId,
        customerPhone: attachedCustomer?.phone ?? sale.customerPhone ?? null,
        cashierId: currentUser,
        packVersionUsed: packMeta?.version ?? null,
        lines: lines.map((l) => ({
          skuId: l.skuId,
          qty: l.qty,
          unitPrice: l.unitPrice,
          discount: l.discount,
          taxRate: l.taxRate,
          batchId: l.batchId ?? null,
          taxInclusive: true,
          hsnCode: names[l.skuId] ? null : null,
        })),
        payments: payments.map((p) => ({
          method: p.method,
          amount: p.amount,
          reference: p.reference,
          status: p.status,
          dueDate: p.method === 'CREDIT' ? (creditDueDate || null) : null,
        })),
        override: hasOverride
          ? { approverName: overrideName.trim(), reason: overrideReason.trim() }
          : null,
      });
      await enqueueDraft(draft); // write-confirmed; throws on quota/denied
      setSale(null);
      setLines([]);
      setPayments([]);
      setAttachedCustomer(null);
      setOffline(false);
      setOfflineOffer(false);
      setOverrideName('');
      setOverrideReason('');
      setQueuedNote(
        `Sale ${draft.invoiceNumber} is saved on this device (#${sequence}) — not on the server yet. It syncs with an acknowledgement when the connection is back.`,
      );
    } catch (e) {
      setError(
        e instanceof Error
          ? `NOT saved — the sale is still on screen: ${e.message}`
          : 'NOT saved — storage failed; the sale is still on screen.',
      );
    } finally {
      setQueueing(false);
    }
  }

  function handleQueueCurrentSale(): void {
    void queueCurrentSale();
  }

  // Debounced product search. All state updates happen inside the timer
  // callback (or the input handler), never synchronously in the effect.
  // Offline, the till searches the products it has seen (last prices).
  useEffect(() => {
    const q = query.trim();
    if (!q) return;
    searchTimer.current = setTimeout(async () => {
      if (offline) {
        const hits = searchPackProducts(packCatalogue, q)
          .filter((p) => p.sellable)
          .map((p) => ({
            skuId: p.skuId,
            skuCode: p.skuCode,
            name: p.name,
            hsnCode: p.hsnCode,
            barcode: p.barcode,
            price: p.price ?? 0,
            taxRate: p.taxRate,
          }));
        setHits(hits);
        return;
      }
      setSearching(true);
      const result = await searchProductsAction(mode, q);
      setSearching(false);
      if (result.ok) setHits(result.items);
      else setError(result.error ?? 'Search failed.');
    }, 300);
    return () => {
      if (searchTimer.current) clearTimeout(searchTimer.current);
    };
  }, [query, mode, offline, packCatalogue]);

  // Live batches for the products on this bill, for the batch picker.
  // Fetched once per SKU; a product with no batches simply has no picker.
  // Demo mode has no batches and offline sales cannot reach Inventory.
  useEffect(() => {
    if (mode !== 'live' || offline) return;
    const missing = [...new Set(lines.map((l) => l.skuId))].filter(
      (skuId) => !(skuId in batchesBySku) && !batchesRequested.current.has(skuId),
    );
    if (missing.length === 0) return;
    for (const skuId of missing) {
      batchesRequested.current.add(skuId);
      listBatchesAction(mode, skuId).then((r) => {
        if (r.ok) {
          setBatchesBySku((prev) => ({ ...prev, [skuId]: r.items }));
        }
      });
    }
  }, [lines, mode, offline, batchesBySku]);

  function handleQueryChange(value: string): void {
    setQuery(value);
    if (!value.trim()) {
      setHits([]);
      setSearching(false);
    }
  }

  function refreshDrafts(): void {
    if (offline) return;
    void listDraftSalesAction(mode, session.id).then((r) => {
      if (r.ok) setDraftSales(r.items);
    });
  }
  // Resume DRAFT sales for this session after refresh/navigation.
  useEffect(() => { refreshDrafts(); // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [mode, session.id]);

  function handleResumeDraft(draft: Sale): void {
    run(() => resumeDraftSaleAction(mode, draft.id), (r) => {
      if (r.state) { applyState(r.state); setReceipt(null); }
      refreshDrafts();
    });
  }

  function handleRemovePayment(paymentId: string): void {
    if (!sale) return;
    if (!window.confirm('Remove this tender? It was entered in error and will be deleted from the draft bill.')) return;
    run(() => removePaymentAction(mode, sale.id, paymentId), (r) => {
      if (r.state) applyState(r.state);
    });
  }
  function handleFailPayment(paymentId: string): void {
    if (!sale) return;
    if (!window.confirm('Mark this tender failed? It will not count towards the bill and cannot be captured later.')) return;
    run(() => failPaymentAction(mode, sale.id, paymentId), (r) => {
      if (r.state) applyState(r.state);
    });
  }

  function refreshHeld(): void {
    if (mode !== 'live') return;
    void listHeldSalesAction(mode, session.storeId).then((r) => {
      if (r.ok) setHeldSales(r.items);
    });
  }

  function handleHold(): void {
    if (!sale || lines.length === 0) return;
    const code = holdCode.trim() || `HOLD-${sale.id.slice(0, 6).toUpperCase()}`;
    run(
      () => holdSaleAction(mode, sale.id, 'Held at till', code),
      () => {
        setLifecycleNote(`Sale held — recall code ${code}.`);
        setSale(null); setLines([]); setPayments([]);
        refreshHeld();
      },
    );
  }

  function handleRecall(held: Sale): void {
    run(
      () => recallSaleAction(mode, held.id, held.recallCode ?? '', session.id),
      (r) => { if (r.state) applyState(r.state); refreshHeld(); },
    );
  }

  function handleShiftToggle(): void {
    if (shiftId) {
      run(() => closeShiftAction(mode, shiftId, null), () => {
        setShiftId(null);
        setLifecycleNote('Shift signed off (blind handover).');
      });
    } else {
      run(() => openShiftAction(mode, session.id, 0), (r) => {
        if (r.shiftId) setShiftId(r.shiftId);
        setLifecycleNote('Shift signed on — sales are attributed to you.');
      });
    }
  }

  function handleCashMovement(): void {
    const amount = Number(movementAmount);
    if (!Number.isFinite(amount) || amount <= 0 || !movementReason.trim()) {
      setError('Drawer movement needs an amount and a reason.');
      return;
    }
    run(
      () => cashMovementAction(mode, session.id, movementType, amount, movementReason.trim()),
      () => {
        setLifecycleNote(`${movementType} ${formatInr(amount)} recorded in the drawer ledger.`);
        setMovementAmount(''); setMovementReason('');
      },
    );
  }

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'F2') { e.preventDefault(); handleHold(); }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sale, lines, holdCode]);

  function handleNewSale(): void {
    setReceipt(null);
    setAttachedCustomer(null);
    run(() => startSale(mode, session), (r) => {
      if (r.state) applyState(r.state);
    });
  }

  function handleAddProduct(hit: ProductHit): void {
    if (!sale) return;
    setNames((prev) => ({ ...prev, [hit.skuId]: hit.name }));
    setQuery('');
    setHits([]);
    if (offline) {
      // Last price from the cache — the cashier confirms it against the
      // shelf; the price cell stays editable until the sale is queued.
      const unitPrice = hit.price ?? 0;
      if (hit.taxRate === null || hit.taxRate === undefined) {
        setError(
          `“${hit.name}” has no GST rate in the master pack (HSN unknown) — it cannot be sold at silent 0%. Sync masters or ask the manager.`,
        );
        return;
      }
      const taxRate = hit.taxRate;
      const line: SaleLine = {
        id: `offline-line-${crypto.randomUUID()}`,
        saleId: sale.id,
        skuId: hit.skuId,
        qty: 1,
        unitPrice,
        discount: 0,
        taxRate,
        taxAmount: lineTaxPaise({ qty: 1, unitPrice, discount: 0, taxRate }) / 100,
        lineTotal: lineTotalPaise({ qty: 1, unitPrice, discount: 0, taxRate }) / 100,
        batchId: null,
        createdAt: new Date().toISOString(),
        updatedAt: new Date().toISOString(),
        version: 1,
      };
      const nextLines = [...lines, line];
      setLines(nextLines);
      setSale(retotalOffline(nextLines, sale));
      return;
    }
    run(
      () =>
        addLine(mode, sale.id, {
          skuId: hit.skuId,
          qty: 1,
          discount: 0,
          hsnCode: hit.hsnCode,
        }),
      (r) => {
        if (r.state) {
          applyState(r.state);
        }
      },
    );
  }

  /** A scanned code (keyboard wedge: the scanner types + Enter). */
  function handleScan(): void {
    if (!sale) return;
    const code = scanCode.trim();
    if (!code) return;
    setScanCode('');
    if (offline) {
      const found = searchPackProducts(packCatalogue, code)[0];
      if (!found) {
        setError(`No goods match the scanned code “${code}” in the master pack on this device.`);
        return;
      }
      if (!found.sellable) {
        setError(`“${found.name}” cannot be sold offline: ${found.blockReason ?? 'blocked in the master pack.'}`);
        return;
      }
      handleAddProduct({
        skuId: found.skuId,
        skuCode: found.skuCode,
        name: found.name,
        hsnCode: found.hsnCode,
        barcode: found.barcode,
        price: found.price ?? 0,
        taxRate: found.taxRate,
      });
      scanInput.current?.focus();
      return;
    }
    run(() => resolveBarcodeAction(mode, code), (r) => {
      if (!r.ok) {
        setError(r.error ?? 'Scan failed.');
        return;
      }
      if (!r.hit) {
        setError(`No goods match the scanned code “${code}”.`);
        return;
      }
      handleAddProduct(r.hit);
      scanInput.current?.focus();
    });
  }

  function handleCapture(paymentId: string): void {
    if (!sale) return;
    if (captureArmed !== paymentId) {
      setCaptureArmed(paymentId);
      return;
    }
    setCaptureArmed(null);
    run(() => capturePaymentAction(mode, sale.id, paymentId), (r) => {
      if (r.state) applyState(r.state);
    });
  }

  function updateOfflineLines(nextLines: SaleLine[]): void {
    if (!sale) return;
    setLines(nextLines);
    setSale(retotalOffline(nextLines, sale));
  }

  function handleQty(line: SaleLine, nextQty: number): void {
    if (!sale || nextQty < 1) return;
    if (offline) {
      updateOfflineLines(
        lines.map((l) =>
          l.id === line.id
            ? {
                ...l,
                qty: nextQty,
                taxAmount:
                  lineTaxPaise({ qty: nextQty, unitPrice: l.unitPrice, discount: l.discount, taxRate: l.taxRate }) / 100,
                lineTotal:
                  lineTotalPaise({ qty: nextQty, unitPrice: l.unitPrice, discount: l.discount, taxRate: l.taxRate }) / 100,
                updatedAt: new Date().toISOString(),
              }
            : l,
        ),
      );
      return;
    }
    run(
      () => replaceLine(mode, sale.id, line, { qty: nextQty, discount: line.discount }),
      (r) => {
        if (r.state) applyState(r.state);
      },
    );
  }

  function handleDiscount(line: SaleLine, raw: string): void {
    if (!sale) return;
    const discount = Number(raw);
    if (!Number.isFinite(discount)) return;
    if (offline) {
      updateOfflineLines(
        lines.map((l) =>
          l.id === line.id
            ? {
                ...l,
                discount,
                taxAmount:
                  lineTaxPaise({ qty: l.qty, unitPrice: l.unitPrice, discount, taxRate: l.taxRate }) / 100,
                lineTotal:
                  lineTotalPaise({ qty: l.qty, unitPrice: l.unitPrice, discount, taxRate: l.taxRate }) / 100,
                updatedAt: new Date().toISOString(),
              }
            : l,
        ),
      );
      return;
    }
    run(
      () => replaceLine(mode, sale.id, line, { qty: line.qty, discount }),
      (r) => {
        if (r.state) applyState(r.state);
      },
    );
  }

  /** Offline only: the charged price is typed by the cashier (the shelf price) — it stands once queued. */
  function handlePrice(line: SaleLine, raw: string): void {
    if (!sale || !offline) return;
    const unitPrice = Number(raw);
    if (!Number.isFinite(unitPrice) || unitPrice < 0) return;
    updateOfflineLines(
      lines.map((l) =>
        l.id === line.id
          ? {
              ...l,
              unitPrice,
              taxAmount:
                lineTaxPaise({ qty: l.qty, unitPrice, discount: l.discount, taxRate: l.taxRate }) / 100,
              lineTotal:
                lineTotalPaise({ qty: l.qty, unitPrice, discount: l.discount, taxRate: l.taxRate }) / 100,
              updatedAt: new Date().toISOString(),
            }
          : l,
      ),
    );
  }

  function handleRemoveLine(line: SaleLine): void {
    if (!sale) return;
    if (offline) {
      updateOfflineLines(lines.filter((l) => l.id !== line.id));
      return;
    }
    run(() => removeLine(mode, sale.id, line.id), (r) => {
      if (r.state) applyState(r.state);
    });
  }

  /** Pick (or clear) the batch on a line. Lines are never edited — the old line is removed and re-added with the same charged price and the new batch. */
  function handleBatch(line: SaleLine, batchId: string | null): void {
    if (!sale || batchId === line.batchId) return;
    if (offline) {
      updateOfflineLines(
        lines.map((l) =>
          l.id === line.id
            ? { ...l, batchId, updatedAt: new Date().toISOString() }
            : l,
        ),
      );
      return;
    }
    run(
      () =>
        replaceLine(mode, sale.id, line, {
          qty: line.qty,
          discount: line.discount,
          batchId,
        }),
      (r) => {
        if (r.state) applyState(r.state);
      },
    );
  }

  function handlePay(): void {
    if (!sale) return;
    // Slice 10 Part B customer tenders: identified customer only,
    // bounded by points balance / udhaar limit / validated coupon.
    if (requiresCustomer(method)) {
      if (!attachedCustomer) {
        setError('Attach a customer first — udhaar, points and coupons need an identified customer.');
        return;
      }
      if (method === 'COUPON' && offline) {
        setError('Coupons cannot be redeemed offline — coupon state is not in the device pack.');
        return;
      }
      if (method === 'POINTS') {
        const balance = attachedCustomer.summary?.loyaltyAccount?.pointsBalance
          ?? attachedCustomer.pack?.pointsBalance ?? 0;
        const pointValue = attachedCustomer.summary?.pointValueRupees ?? 0.25;
        const wanted = Number(pointsToRedeem);
        const cap = maxRedeemablePoints(balance, pointValue, remaining);
        if (!Number.isInteger(wanted) || wanted <= 0 || wanted > cap) {
          setError(`Redeem between 1 and ${cap} points on this bill (balance ${balance}).`);
          return;
        }
        const amount = pointsValueRupees(wanted, pointValue);
        const reference = pointsTenderReference(
          offline ? attachedCustomer.customerId : sale.id, wanted);
        // Offline PTS reference binds to customer (no server sale id yet);
        // ingestion conflicts it for reconciliation, never double-spends.
        takePayment(amount, offline
          ? `PTS:${attachedCustomer.customerId}:${wanted}` : reference);
        setPointsToRedeem('');
        return;
      }
      if (method === 'CREDIT') {
        const amount = Number(payAmount);
        if (!Number.isFinite(amount) || amount <= 0) {
          setError('Payment must be more than zero.');
          return;
        }
        const credit = attachedCustomer.summary?.creditAccount ?? null;
        const packAvailable = attachedCustomer.pack
          ? Math.max(0, attachedCustomer.pack.udhaarLimit
              - attachedCustomer.pack.udhaarBalance)
          : null;
        const within = offline
          ? packAvailable !== null && amount <= packAvailable
          : creditWithinLimit(credit, amount);
        if (!within) {
          setError(offline
            ? `Udhaar exceeds the pack balance available (${formatInr(packAvailable ?? 0)}, stale) — bounded offline.`
            : `Udhaar exceeds the available limit (${formatInr(udhaarAvailable(credit))}).`);
          return;
        }
        takePayment(amount, attachedCustomer.customerId);
        return;
      }
      // COUPON (online): validate first, tender = validated discount.
      const code = payReference.trim();
      if (!code) {
        setError('Enter the coupon code.');
        return;
      }
      run(
        () => validateCouponAction(mode, code, grandTotal, attachedCustomer.customerId),
        (r) => {
          if (!r.ok || r.discountAmount === undefined) {
            setError(r.error ?? 'Coupon check failed.');
            return;
          }
          takePayment(Math.min(r.discountAmount, remaining), code.toUpperCase());
        },
      );
      return;
    }
    const amount = Number(payAmount);
    if (!Number.isFinite(amount) || amount <= 0) {
      setError('Payment must be more than zero.');
      return;
    }
    takePayment(amount, payReference.trim() || null);
  }

  function takePayment(amount: number, reference: string | null): void {
    if (!sale) return;
    if (offline) {
      const payment: SalePayment = {
        id: `offline-payment-${crypto.randomUUID()}`,
        saleId: sale.id,
        method,
        amount,
        reference,
        status: 'AUTHORISED',
        createdAt: new Date().toISOString(),
        updatedAt: new Date().toISOString(),
        version: 1,
      };
      setPayments([...payments, payment]);
      setPayAmount('');
      setPayReference('');
      return;
    }
    run(
      () => addPayment(mode, sale.id, {
        method, amount, reference,
        dueDate: method === 'CREDIT' ? (creditDueDate || null) : null,
      }),
      (r) => {
        if (r.state) {
          applyState(r.state);
          setPayAmount('');
          setPayReference('');
        }
      },
    );
  }

  function handleComplete(): void {
    if (!sale) return;
    if (mode === 'demo' && !demoAck) {
      setError('Demo mode: acknowledge the demo banner before money actions.');
      return;
    }
    if (offline) {
      if (lines.length === 0 || paid < grandTotal || grandTotal <= 0) {
        setError('The sale needs at least one line and payment covering the total.');
        return;
      }
      void queueCurrentSale();
      return;
    }
    run(() => completeSaleAction(mode, sale.id), (r) => {
      if (r.state) {
        setReceipt({
          sale: r.state.sale,
          lines: r.state.lines,
          payments: r.state.payments,
        });
        applyState(r.state);
        if (r.todaySales) setBills(r.todaySales);
      }
    });
  }

  function handleVoidConfirm(): void {
    if (!voiding) return;
    const target = voiding;
    run(
      () => voidSaleAction(mode, target.id, voidReason, voidApprover.trim()),
      (r) => {
        if (r.todaySales) setBills(r.todaySales);
        if (receipt && receipt.sale.id === target.id) setReceipt(null);
        if (sale && sale.id === target.id) {
          // The voided bill leaves the till — ready for the next customer.
          setSale(null);
          setLines([]);
          setPayments([]);
        }
        setVoiding(null);
        setVoidApprover('');
      },
    );
  }

  const lineName = (line: SaleLine): string =>
    names[line.skuId] ?? shortId(line.skuId);

  /** The batch code for a line, or the id's first 8 characters when the batch list has not been fetched. */
  const batchLabel = (line: SaleLine): string => {
    if (!line.batchId) return '';
    const found = (batchesBySku[line.skuId] ?? []).find(
      (b) => b.id === line.batchId,
    );
    return found ? found.batchCode : shortId(line.batchId);
  };

  return (
    <div>
      <div className="mb-4 flex flex-wrap items-center gap-3 rounded-lg border border-[#1e293b] bg-[#111a2e] px-4 py-3 text-sm text-slate-300">
        <span>
          <b className="text-white">{tillLabel}</b> · {storeLabel}
        </span>
        <span>
          Opened {new Date(session.openedAt).toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit' })}
        </span>
        <span>Opening cash {formatInr(session.openingCash)}</span>
        <span className="ml-auto text-slate-400">You: {shortId(currentUser)}</span>
      </div>

      {mode === 'live' && !offline ? (
        <div className="mb-4 flex flex-wrap items-center gap-2 rounded-lg border border-[#1e293b] bg-[#111a2e] px-4 py-3 text-sm text-slate-300">
          <button type="button" className={btnSecondary} onClick={handleShiftToggle} disabled={isPending}>
            {shiftId ? 'Sign off shift' : 'Sign on shift'}
          </button>
          <button type="button" className={btnSecondary} onClick={refreshHeld} disabled={isPending}>
            Held sales ({heldSales.length})
          </button>
          {heldSales.map((held) => (
            <button key={held.id} type="button" className={btnSecondary}
              onClick={() => handleRecall(held)} disabled={isPending}>
              Recall {held.recallCode ?? held.invoiceNumber} · {formatInr(held.grandTotal)}
            </button>
          ))}
          <select aria-label="Drawer movement type" value={movementType}
            onChange={(e) => setMovementType(e.target.value)}
            className="rounded-lg border border-[#1e293b] bg-[#0b1220] px-2 py-1.5 text-sm">
            <option value="PAID_IN">Paid in</option>
            <option value="PAID_OUT">Paid out</option>
            <option value="PETTY">Petty</option>
            <option value="SUPPLIER_PAYMENT">Supplier payment</option>
            <option value="DROP">Drop to safe</option>
            <option value="PICKUP">Pickup</option>
            <option value="REFUND_CASH">Cash refund</option>
          </select>
          <input aria-label="Drawer movement amount" type="number" min={0}
            value={movementAmount} onChange={(e) => setMovementAmount(e.target.value)}
            placeholder="Amount" className="w-28 rounded-lg border border-[#1e293b] bg-[#0b1220] px-2 py-1.5 text-sm" />
          <input aria-label="Drawer movement reason" type="text"
            value={movementReason} onChange={(e) => setMovementReason(e.target.value)}
            placeholder="Reason (required)" className="w-44 rounded-lg border border-[#1e293b] bg-[#0b1220] px-2 py-1.5 text-sm" />
          <button type="button" className={btnSecondary} onClick={handleCashMovement} disabled={isPending}>
            Record drawer movement
          </button>
          {lifecycleNote ? <span role="status" className="text-teal-300">{lifecycleNote}</span> : null}
        </div>
      ) : null}

      {!offline && draftSales.filter((d) => d.id !== sale?.id).length > 0 ? (
        <div className="mb-4 flex flex-wrap items-center gap-2 rounded-lg border border-amber-500/60 bg-amber-500/10 px-4 py-3 text-sm text-amber-100">
          <span className="font-semibold">Draft sales to resume ({draftSales.filter((d) => d.id !== sale?.id).length})</span>
          {draftSales.filter((d) => d.id !== sale?.id).map((d) => (
            <button key={d.id} type="button" className={btnSecondary}
              onClick={() => handleResumeDraft(d)} disabled={isPending}>
              Resume {d.invoiceNumber} · {formatInr(d.grandTotal)}
            </button>
          ))}
          <button type="button" className={btnSecondary} onClick={refreshDrafts} disabled={isPending}>
            Refresh drafts
          </button>
        </div>
      ) : null}

      {error ? (
        <p role="alert" className="mb-4 rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
          {error}
        </p>
      ) : null}

      {queuedNote ? (
        <p role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm font-semibold text-amber-300">
          {queuedNote}
        </p>
      ) : null}

      {mode === 'demo' ? (
        <div role="alert" className="mb-4 rounded-lg border border-fuchsia-500 bg-fuchsia-500/10 px-4 py-3 text-sm text-fuchsia-200">
          <b>DEMO DATA</b> — figures are seeded samples, not your shop.
          Money actions stay blocked until you acknowledge.
          <label className="ml-3 inline-flex items-center gap-2">
            <input
              type="checkbox"
              checked={demoAck}
              onChange={(e) => setDemoAck(e.target.checked)}
            />
            I understand this is demo
          </label>
        </div>
      ) : null}

      {offline ? (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200">
          <p>
            Offline — selling from the master pack on this device (
            {packAgeLabel(packMeta)}). Charged prices stand; the server
            revalidates price/tax/stock at ingestion and raises conflicts
            instead of repricing. The sale is queued durably, not posted,
            until the server acknowledges it.
          </p>
          {policyMessages.map((message) => (
            <p key={message} className="mt-1 font-semibold">{message}</p>
          ))}
          <div className="mt-2 flex flex-wrap gap-2">
            <input
              className="rounded-lg border border-amber-500/50 bg-[#0b1220] px-3 py-1.5 text-sm text-slate-100"
              placeholder="Manager override name"
              value={overrideName}
              onChange={(e) => setOverrideName(e.target.value)}
            />
            <input
              className="rounded-lg border border-amber-500/50 bg-[#0b1220] px-3 py-1.5 text-sm text-slate-100"
              placeholder="Override reason"
              value={overrideReason}
              onChange={(e) => setOverrideReason(e.target.value)}
            />
          </div>
        </div>
      ) : null}

      {offlineOffer && !offline && sale !== null ? (
        <div className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200">
          <p>The connection is down. The sale in progress is safe in this till.</p>
          <button
            type="button"
            className="mt-2 rounded-lg bg-teal-500 px-4 py-2 font-semibold text-[#0b1220] hover:bg-teal-400 disabled:cursor-not-allowed disabled:opacity-40"
            onClick={handleQueueCurrentSale}
            disabled={isPending}
          >
            Save this sale offline
          </button>
        </div>
      ) : null}

      {receipt ? (
        <Dashlet
          title={`Receipt — ${receipt.sale.invoiceNumber}`}
          pill={{ label: receipt.sale.status, tone: 'green' }}
        >
          <style>{`@media print { body * { visibility: hidden !important; } #till-receipt, #till-receipt * { visibility: visible !important; } #till-receipt { position: absolute; left: 0; top: 0; width: 100%; background: #fff !important; color: #000 !important; } #till-receipt * { color: #000 !important; background: transparent !important; border-color: #bbb !important; } }`}</style>
          <div id="till-receipt">
            <p className="text-sm font-semibold">Anaya Living — {storeLabel}{mode === 'demo' ? ' — DEMO, NOT A REAL BILL' : ''}</p>
            <p className="text-sm text-slate-400">
              {tillLabel} · {receipt.sale.invoiceNumber} ·{' '}
              {new Date(receipt.sale.updatedAt).toLocaleString('en-IN')}
            </p>
            <table className="mt-2 w-full text-sm">
              <thead>
                <tr className="text-left text-slate-400">
                  <th className="py-1">Goods</th>
                  <th className="py-1">Price</th>
                  <th className="py-1">How many</th>
                  <th className="py-1 text-right">Total</th>
                </tr>
              </thead>
              <tbody>
                {receipt.lines.map((l) => (
                  <tr key={l.id} className="border-t border-slate-800">
                    <td className="py-2">
                      {lineName(l)}
                      {l.batchId ? (
                        <span className="block text-xs text-slate-500">
                          Batch {batchLabel(l)}
                        </span>
                      ) : null}
                    </td>
                    <td className="py-2">{formatInr(l.unitPrice)}</td>
                    <td className="py-2">{l.qty}</td>
                    <td className="py-2 text-right">{formatInr(l.lineTotal)}</td>
                  </tr>
                ))}
                <tr className="border-t border-slate-800 font-semibold">
                  <td className="py-2">Bill total</td>
                  <td />
                  <td />
                  <td className="py-2 text-right">{formatInr(receipt.sale.grandTotal)}</td>
                </tr>
              </tbody>
            </table>
            <p className="mt-2 text-sm text-slate-300">
              Paid {formatInr(paidTotal(receipt.payments))}
              {changeDue(receipt.sale.grandTotal, paidTotal(receipt.payments)) > 0
                ? ` · Change ${formatInr(changeDue(receipt.sale.grandTotal, paidTotal(receipt.payments)))}`
                : ''}
            </p>
            <ul className="mt-1 space-y-0.5 text-sm text-slate-300">
              {receipt.payments.map((p) => (
                <li key={p.id}>
                  {p.method} · {formatInr(p.amount)} · {p.status}
                  {p.reference ? ` · Ref: ${p.reference}` : ''}
                </li>
              ))}
            </ul>
            {mode === 'demo' ? (
              <p className="mt-2 text-sm font-semibold text-amber-300">
                Demo — not a real sale
              </p>
            ) : null}
          </div>
          {!receipt.sale.customerId && mode === 'live' ? (
            <div className="mt-4 print:hidden">
              <p className="mb-1 text-sm text-slate-300">
                Walk-in bill — attach a customer after the sale
                (needs the pos.customer.attach permission; points earn
                retroactively):
              </p>
              <CustomerPicker
                mode={mode} offline={false} saleId={receipt.sale.id}
                attached={attachedCustomer}
                packCustomers={packCustomerRows}
                packVersion={packMeta?.version ?? null}
                afterCompletion
                onAttached={setAttachedCustomer}
                onState={(state) => {
                  applyState(state);
                  setReceipt((prev) => prev ? { ...prev, sale: state.sale } : prev);
                }}
                onError={setError}
              />
            </div>
          ) : null}
          <div className="mt-4 flex flex-wrap gap-2 print:hidden">
            <button type="button" className={btnPrimary} onClick={handleNewSale} disabled={isPending}>
              New sale
            </button>
            <button
              type="button"
              className={btnSecondary}
              onClick={() => window.print()}
            >
              Print receipt
            </button>
            <button
              type="button"
              className={btnSecondary}
              onClick={() => setVoiding(receipt.sale)}
              disabled={isPending}
            >
              Void this sale
            </button>
          </div>
        </Dashlet>
      ) : sale === null ? (
        <Dashlet title="Start selling">
          <p className="text-sm text-slate-300">
            Scan or pick the goods, take the payment, hand over the bill.
          </p>
          <div className="mt-3 flex flex-wrap gap-2">
            <button type="button" className={btnPrimary} onClick={handleNewSale} disabled={isPending}>
              New sale
            </button>
            {offlineOffer ? (
              <button
                type="button"
                className={btnSecondary}
                onClick={handleStartOfflineSale}
                disabled={isPending}
              >
                Start offline sale
              </button>
            ) : null}
          </div>
          {offlineOffer ? (
            <p className="mt-2 text-sm text-amber-200">
              The services are unreachable. An offline sale uses the products
              this till has seen, at their last prices — check each price
              against the shelf. It queues here and syncs when you are back
              online.
            </p>
          ) : null}
        </Dashlet>
      ) : (
        <div className="grid grid-cols-1 gap-3 lg:grid-cols-5">
          <div className="lg:col-span-3">
            <Dashlet title={`Bill ${sale.invoiceNumber}`} pill={{ label: sale.status, tone: 'blue' }}>
              <div className="mb-3">
                <CustomerPicker
                  mode={mode} offline={offline} saleId={sale.id}
                  attached={attachedCustomer}
                  packCustomers={packCustomerRows}
                  packVersion={packMeta?.version ?? null}
                  onAttached={(next) => {
                    setAttachedCustomer(next);
                    if (offline && next) {
                      setSale({ ...sale, customerId: next.customerId,
                        customerPhone: next.phone });
                    }
                  }}
                  onState={applyState}
                  onError={setError}
                />
              </div>
              <label htmlFor="till-scan" className="mb-1 block text-sm font-medium text-slate-300">
                Scan a barcode
              </label>
              <div className="flex gap-2">
                <input
                  id="till-scan"
                  ref={scanInput}
                  type="text"
                  value={scanCode}
                  onChange={(e) => setScanCode(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter') {
                      e.preventDefault();
                      handleScan();
                    }
                  }}
                  placeholder="Scan or type the code, then Enter"
                  className={inputClass}
                  autoComplete="off"
                  autoFocus
                />
                <button
                  type="button"
                  className={btnSecondary}
                  onClick={handleScan}
                  disabled={isPending || !scanCode.trim()}
                >
                  Add
                </button>
              </div>
              <p className="mt-1 text-xs text-slate-500">
                The scanner types the code and presses Enter. It matches the
                barcode first, then the product code, then the name.
              </p>
              <label htmlFor="till-search" className="mb-1 mt-4 block text-sm font-medium text-slate-300">
                Search goods
              </label>
              <input
                id="till-search"
                type="search"
                value={query}
                onChange={(e) => handleQueryChange(e.target.value)}
                placeholder="Type a product name — Colgate, Toor Dal, Amul Milk…"
                className={inputClass}
                autoComplete="off"
              />
              {searching ? (
                <p className="mt-2 text-sm text-slate-400">Searching…</p>
              ) : hits.length > 0 ? (
                <ul className="mt-2 divide-y divide-slate-800 rounded-lg border border-[#1e293b]">
                  {hits.map((hit) => (
                    <li key={hit.skuId}>
                      <button
                        type="button"
                        className="flex w-full items-center justify-between px-3 py-2 text-left text-sm hover:bg-slate-800"
                        onClick={() => handleAddProduct(hit)}
                        disabled={isPending}
                      >
                        <span>
                          {hit.name}
                          <span className="ml-2 text-slate-500">{hit.skuCode}</span>
                        </span>
                        <span className="text-slate-300">
                          {hit.price !== undefined ? formatInr(hit.price) : 'price at till'}
                        </span>
                      </button>
                    </li>
                  ))}
                </ul>
              ) : query.trim() ? (
                <p className="mt-2 text-sm text-slate-400">
                  {offline
                    ? 'No goods match that in what this till has seen.'
                    : 'No goods match that name.'}
                </p>
              ) : (
                <p className="mt-2 text-sm text-slate-400">
                  {offline
                    ? 'Searching the products this till has seen — last prices shown, check each against the shelf.'
                    : 'Prices come from Pricing at sale time — the charged price stands.'}
                </p>
              )}

              {lines.length === 0 ? (
                <p className="mt-4 text-sm text-slate-400">No goods on this bill yet.</p>
              ) : (
                <table className="mt-4 w-full text-sm">
                  <thead>
                    <tr className="text-left text-slate-400">
                      <th className="py-1">Goods</th>
                      <th className="py-1">Price</th>
                      <th className="py-1">How many</th>
                      <th className="py-1">Discount</th>
                      <th className="py-1 text-right">Total</th>
                      <th className="py-1" aria-label="Remove" />
                    </tr>
                  </thead>
                  <tbody>
                    {lines.map((line) => (
                      <tr key={line.id} className="border-t border-slate-800 align-top">
                        <td className="py-2">
                          {lineName(line)}
                          {mode === 'live' &&
                          !offline &&
                          (batchesBySku[line.skuId] ?? []).length > 0 ? (
                            <span className="mt-1 block">
                              <select
                                aria-label={`Batch for ${lineName(line)}`}
                                value={line.batchId ?? ''}
                                onChange={(e) =>
                                  handleBatch(line, e.target.value || null)
                                }
                                className="w-40 rounded border border-[#334155] bg-[#0b1220] px-2 py-1 text-xs text-white"
                                disabled={isPending}
                              >
                                <option value="">No batch</option>
                                {(batchesBySku[line.skuId] ?? []).map((b) => (
                                  <option key={b.id} value={b.id}>
                                    {b.batchCode}
                                    {b.expiryDate ? ` · exp ${b.expiryDate}` : ''}
                                  </option>
                                ))}
                              </select>
                            </span>
                          ) : line.batchId ? (
                            <span className="block text-xs text-slate-500">
                              Batch {batchLabel(line)}
                            </span>
                          ) : null}
                        </td>
                        <td className="py-2">
                          {offline ? (
                            <input
                              type="number"
                              min={0}
                              step="1"
                              defaultValue={line.unitPrice}
                              key={`${line.id}-${line.unitPrice}`}
                              aria-label={`Price of ${lineName(line)}`}
                              className="w-20 rounded border border-[#334155] bg-[#0b1220] px-2 py-1 text-sm text-white"
                              onBlur={(e) => {
                                if (Number(e.target.value) !== line.unitPrice) {
                                  handlePrice(line, e.target.value);
                                }
                              }}
                            />
                          ) : (
                            formatInr(line.unitPrice)
                          )}
                        </td>
                        <td className="py-2">
                          <span className="inline-flex items-center gap-1">
                            <button
                              type="button"
                              aria-label={`One fewer ${lineName(line)}`}
                              className="h-7 w-7 rounded border border-[#334155] text-slate-300 hover:bg-slate-800 disabled:opacity-40"
                              onClick={() => handleQty(line, line.qty - 1)}
                              disabled={isPending || line.qty <= 1}
                            >
                              −
                            </button>
                            <span className="w-6 text-center">{line.qty}</span>
                            <button
                              type="button"
                              aria-label={`One more ${lineName(line)}`}
                              className="h-7 w-7 rounded border border-[#334155] text-slate-300 hover:bg-slate-800 disabled:opacity-40"
                              onClick={() => handleQty(line, line.qty + 1)}
                              disabled={isPending}
                            >
                              +
                            </button>
                          </span>
                        </td>
                        <td className="py-2">
                          <input
                            type="number"
                            min={0}
                            max={line.qty * line.unitPrice}
                            step="1"
                            defaultValue={line.discount}
                            key={`${line.id}-${line.discount}`}
                            aria-label={`Discount on ${lineName(line)}`}
                            className="w-20 rounded border border-[#334155] bg-[#0b1220] px-2 py-1 text-sm text-white"
                            onBlur={(e) => {
                              if (Number(e.target.value) !== line.discount) {
                                handleDiscount(line, e.target.value);
                              }
                            }}
                          />
                        </td>
                        <td className="py-2 text-right">{formatInr(line.lineTotal)}</td>
                        <td className="py-2 text-right">
                          <button
                            type="button"
                            aria-label={`Remove ${lineName(line)}`}
                            className="rounded px-2 py-1 text-sm text-red-300 hover:bg-red-950 disabled:opacity-40"
                            onClick={() => handleRemoveLine(line)}
                            disabled={isPending}
                          >
                            ✕
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </Dashlet>
          </div>

          <div className="lg:col-span-2">
            <Dashlet title="Take the payment">
              <dl className="space-y-1 text-sm">
                <div className="flex justify-between">
                  <dt className="text-slate-400">Subtotal</dt>
                  <dd>{formatInr(sale.subtotal)}</dd>
                </div>
                {sale.discountTotal > 0 ? (
                  <div className="flex justify-between">
                    <dt className="text-slate-400">Discount</dt>
                    <dd>−{formatInr(sale.discountTotal)}</dd>
                  </div>
                ) : null}
                {sale.taxTotal > 0 ? (
                  <div className="flex justify-between">
                    <dt className="text-slate-400">Tax</dt>
                    <dd>{formatInr(sale.taxTotal)}</dd>
                  </div>
                ) : null}
                <div className="flex justify-between border-t border-slate-800 pt-1 text-base font-semibold">
                  <dt>Bill total</dt>
                  <dd>{formatInr(sale.grandTotal)}</dd>
                </div>
                <div className="flex justify-between">
                  <dt className="text-slate-400">Paid</dt>
                  <dd>{formatInr(paid)}</dd>
                </div>
                <div className="flex justify-between">
                  <dt className="text-slate-400">Still to pay</dt>
                  <dd>{formatInr(remaining)}</dd>
                </div>
              </dl>

              <div className="mt-4 flex flex-wrap gap-2" role="group" aria-label="Payment method">
                {PAYMENT_METHODS.map((m) => (
                  <button
                    key={m}
                    type="button"
                    aria-pressed={method === m}
                    onClick={() => setMethod(m)}
                    className={`rounded-lg border px-3 py-2 text-sm font-semibold ${
                      method === m
                        ? 'border-teal-500 bg-teal-500/15 text-teal-300'
                        : 'border-[#334155] text-slate-300 hover:bg-slate-800'
                    }`}
                  >
                    {METHOD_LABELS[m]}
                  </button>
                ))}
              </div>

              <div className="mt-3">
                <label
                  htmlFor="pay-reference"
                  className="mb-1 block text-sm font-medium text-slate-300"
                >
                  {method === 'VOUCHER'
                    ? 'Voucher code'
                    : method === 'COUPON'
                      ? 'Coupon code'
                      : method === 'POINTS'
                        ? 'Points to redeem'
                        : method === 'CREDIT'
                          ? 'Udhaar due date'
                          : method === 'UPI'
                        ? 'UPI transaction id (optional)'
                        : method === 'CARD'
                          ? 'Card authorisation code (optional)'
                          : 'Reference (optional)'}
                </label>
                {method === 'POINTS' ? (
                  <input id="pay-reference" type="number" min={1} step={1}
                    value={pointsToRedeem}
                    onChange={(e) => setPointsToRedeem(e.target.value)}
                    placeholder="How many points?"
                    className={inputClass} autoComplete="off" />
                ) : method === 'CREDIT' ? (
                  <input id="pay-reference" type="date"
                    value={creditDueDate}
                    onChange={(e) => setCreditDueDate(e.target.value)}
                    className={inputClass} autoComplete="off" />
                ) : (
                  <input
                    id="pay-reference"
                    type="text"
                    value={payReference}
                    onChange={(e) => setPayReference(e.target.value)}
                    placeholder={
                      method === 'VOUCHER'
                        ? 'Enter the voucher code'
                        : method === 'COUPON'
                          ? 'Enter the coupon code (one per bill)'
                          : method === 'UPI'
                            ? 'e.g. the UPI transaction id'
                            : method === 'CARD'
                              ? 'e.g. the authorisation code'
                              : 'e.g. a till note or reference'
                    }
                    className={inputClass}
                    autoComplete="off"
                  />
                )}
                {requiresCustomer(method) && !attachedCustomer ? (
                  <p className="mt-1 text-xs text-amber-200">
                    Attach a customer above first — no walk-in udhaar,
                    points or coupon.
                  </p>
                ) : null}
              </div>

              <label htmlFor="pay-amount" className="mb-1 mt-3 block text-sm font-medium text-slate-300">
                Amount
              </label>
              <div className="flex gap-2">
                <input
                  id="pay-amount"
                  type="number"
                  min={1}
                  step="1"
                  value={payAmount}
                  onChange={(e) => setPayAmount(e.target.value)}
                  placeholder={remaining > 0 ? `₹${remaining}` : '0'}
                  className={inputClass}
                />
                {remaining > 0 ? (
                  <button
                    type="button"
                    className={btnSecondary}
                    onClick={() => setPayAmount(String(remaining))}
                  >
                    Full
                  </button>
                ) : null}
              </div>
              <button
                type="button"
                className={`${btnPrimary} mt-3 w-full`}
                onClick={handlePay}
                disabled={isPending || sale.status !== 'DRAFT'}
              >
                Take payment
              </button>

              {payments.length > 0 ? (
                <ul className="mt-3 space-y-1 text-sm text-slate-300">
                  {payments.map((p) => (
                    <li key={p.id} className="flex flex-wrap items-center justify-between gap-2 border-t border-slate-800 pt-1">
                      <span>
                        {p.method} · {p.status}
                        {p.reference ? ` · ${p.reference}` : ''}
                      </span>
                      <span className="flex items-center gap-2">
                        <span>{formatInr(p.amount)}</span>
                        {p.status === 'AUTHORISED' ? (
                          <>
                          <button
                            type="button"
                            className="rounded border border-teal-500/60 px-2 py-1 text-xs font-semibold text-teal-300 hover:bg-teal-500/10 disabled:opacity-40"
                            onClick={() => handleCapture(p.id)}
                            disabled={isPending}
                          >
                            {captureArmed === p.id
                              ? p.method === 'CASH'
                                ? 'Confirm capture'
                                : 'Terminal approved — capture'
                              : 'Capture'}
                          </button>
                          {!offline ? (
                            <>
                            <button type="button"
                              className="rounded border border-slate-500 px-2 py-1 text-xs font-semibold text-slate-200 hover:bg-slate-800 disabled:opacity-40"
                              onClick={() => handleRemovePayment(p.id)} disabled={isPending}>
                              Remove tender
                            </button>
                            <button type="button"
                              className="rounded border border-red-900 px-2 py-1 text-xs font-semibold text-red-300 hover:bg-red-950 disabled:opacity-40"
                              onClick={() => handleFailPayment(p.id)} disabled={isPending}>
                              Mark failed
                            </button>
                            </>
                          ) : null}
                          </>
                        ) : null}
                      </span>
                    </li>
                  ))}
                </ul>
              ) : null}
              <p className="mt-2 text-xs text-slate-500">
                Capturing a UPI or Card payment confirms it was approved at
                the terminal. Cash is captured directly.
              </p>

              <button
                type="button"
                className={`${btnPrimary} mt-4 w-full`}
                onClick={handleComplete}
                disabled={isPending || !canComplete}
              >
                {offline ? 'Complete & queue offline' : 'Complete sale'}
              </button>
              {!canComplete && lines.length > 0 ? (
                <p className="mt-2 text-sm text-slate-400">
                  {paid < grandTotal
                    ? `Still to pay ${formatInr(remaining)} before the sale can complete.`
                    : 'Add at least one line to complete the sale.'}
                </p>
              ) : null}
              <p className="mt-2 text-sm text-slate-400">
                Split tender: add each method separately. Change is given
                in cash only; UPI/card must be captured before completing.
              </p>
              {!offline && lines.length > 0 ? (
                <div className="mt-3 flex flex-wrap gap-2">
                  <input aria-label="Recall code" type="text" value={holdCode}
                    onChange={(e) => setHoldCode(e.target.value)}
                    placeholder="Recall code (optional)"
                    className="rounded-lg border border-[#1e293b] bg-[#0b1220] px-2 py-1.5 text-sm" />
                  <button type="button" className={btnSecondary}
                    onClick={handleHold} disabled={isPending}>
                    Hold sale (F2)
                  </button>
                </div>
              ) : null}
            </Dashlet>
          </div>
        </div>
      )}

      <div className="mt-4">
        <Dashlet title="Bills today">
          {bills.length === 0 ? (
            <p className="text-sm text-slate-400">No completed bills yet today.</p>
          ) : (
            <ul className="divide-y divide-slate-800 text-sm">
              {bills.map((b) => (
                <li key={b.id} className="flex flex-wrap items-center gap-2 py-2">
                  <span className="font-medium">{b.invoiceNumber}</span>
                  <span className="text-slate-400">{formatInr(b.grandTotal)}</span>
                  <StatusPill tone={b.status === 'COMPLETED' ? 'green' : 'red'}>
                    {b.status}
                  </StatusPill>
                  {b.status === 'COMPLETED' ? (
                    <button
                      type="button"
                      className="ml-auto rounded border border-red-900 px-2 py-1 text-xs text-red-300 hover:bg-red-950 disabled:opacity-40"
                      onClick={() => setVoiding(b)}
                      disabled={isPending}
                    >
                      Void
                    </button>
                  ) : null}
                </li>
              ))}
            </ul>
          )}
        </Dashlet>
      </div>

      {voiding ? (
        <div
          role="dialog"
          aria-modal="true"
          aria-label={`Void ${voiding.invoiceNumber}`}
          className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4"
        >
          <div className="w-full max-w-md rounded-xl border border-[#1e293b] bg-[#111a2e] p-5">
            <h2 className="text-lg font-semibold text-white">
              Void {voiding.invoiceNumber} — {formatInr(voiding.grandTotal)}
            </h2>
            <p className="mt-1 text-sm text-slate-400">
              A void is recorded, never deleted. The person approving it must
              be a different person from you.
            </p>
            <label htmlFor="void-reason" className="mb-1 mt-4 block text-sm font-medium text-slate-300">
              Reason
            </label>
            <select
              id="void-reason"
              value={voidReason}
              onChange={(e) => setVoidReason(e.target.value)}
              className={inputClass}
            >
              {VOID_REASONS.map((r) => (
                <option key={r.code} value={r.code}>
                  {r.label}
                </option>
              ))}
            </select>
            <label htmlFor="void-approver" className="mb-1 mt-3 block text-sm font-medium text-slate-300">
              {mode === 'demo' ? 'Approver’s name' : 'Manager approval token'}
            </label>
            <input
              id="void-approver"
              type={mode === 'demo' ? 'text' : 'password'}
              value={voidApprover}
              onChange={(e) => setVoidApprover(e.target.value)}
              placeholder={mode === 'demo' ? 'e.g. Store Manager' : 'Manager pastes their sign-in token'}
              className={inputClass}
              autoComplete="off"
            />
            <p className="mt-1 text-xs text-slate-500">
              You are {shortId(currentUser)}. A different manager must approve with their own sign-in.
            </p>
            {error ? (
              <p role="alert" className="mt-3 rounded-lg border border-red-900 bg-red-950/60 px-3 py-2 text-sm text-red-200">
                {error}
              </p>
            ) : null}
            <div className="mt-4 flex gap-2">
              <button
                type="button"
                className="flex-1 rounded-lg bg-red-600 px-4 py-2.5 font-semibold text-white hover:bg-red-500 disabled:opacity-40"
                onClick={handleVoidConfirm}
                disabled={isPending || !voidApprover.trim()}
              >
                Void this sale
              </button>
              <button
                type="button"
                className={btnSecondary}
                onClick={() => {
                  setVoiding(null);
                  setVoidApprover('');
                  setError(null);
                }}
              >
                Keep it
              </button>
            </div>
          </div>
        </div>
      ) : null}
    </div>
  );
}
