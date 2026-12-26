namespace Anaya.Shared.Contracts;

/// <summary>
/// Event contracts published by the Catalog service (and consumed by other
/// services through the outbox). Records only — no behaviour, no dependencies.
/// </summary>
// Slice 4 (S-E3.5): master events carry the full snapshot the POS pack
// needs, as optional trailing fields so older payloads still deserialize.
// IsActive=false on CatalogSkuUpdated is the deactivation cascade signal.
public sealed record CatalogSkuCreated(Guid TenantId, Guid SkuId, string SkuCode, string Name, DateTimeOffset OccurredAt,
    Guid? CategoryId = null, Guid? BrandId = null, Guid? BaseUomId = null, string? HsnCode = null,
    string? Barcode = null, string? PluCode = null, bool IsActive = true);

public sealed record CatalogSkuUpdated(Guid TenantId, Guid SkuId, string SkuCode, DateTimeOffset OccurredAt,
    string? Name = null, Guid? CategoryId = null, Guid? BrandId = null, Guid? BaseUomId = null,
    string? HsnCode = null, string? Barcode = null, string? PluCode = null, bool IsActive = true);

public sealed record CatalogCategoryCreated(Guid TenantId, Guid CategoryId, string Code, string Name, DateTimeOffset OccurredAt);

public sealed record CatalogCategoryUpdated(Guid TenantId, Guid CategoryId, string Code, string Name, DateTimeOffset OccurredAt);

public sealed record CatalogUomCreated(Guid TenantId, Guid UomId, string Code, DateTimeOffset OccurredAt,
    string? Name = null);

public sealed record CatalogUomUpdated(Guid TenantId, Guid UomId, string Code, DateTimeOffset OccurredAt,
    string? Name = null);

/// <summary>HSN master created (Slice 5): the POS pack carries HSN + GST
/// rate so an offline till taxes from the pack, not a last-seen cache.</summary>
public sealed record CatalogHsnMasterCreated(Guid TenantId, Guid HsnMasterId,
    string HsnCode, string? Description, decimal? GstRate, DateTimeOffset OccurredAt);

public sealed record CatalogTaxSlabCreated(Guid TenantId, Guid TaxSlabId, string Code,
    decimal? CgstRate, decimal? SgstRate, decimal? IgstRate,
    DateOnly? EffectiveFrom, DateOnly? EffectiveTo, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the Pricing service (port 5003).
/// PriceChanged is published both by a direct SetPrice and by applying an
/// approved price-change request; PriceChangeApproved is published at
/// approval time, before the price itself changes.
/// </summary>
public sealed record PricingPriceChanged(Guid TenantId, Guid SkuId, Guid PriceListId,
    decimal? OldPrice, decimal NewPrice, DateTimeOffset OccurredAt,
    decimal? Mrp = null, DateOnly? ValidFrom = null, DateOnly? ValidTo = null);

public sealed record PricingPriceChangeApproved(Guid TenantId, Guid RequestId, Guid SkuId,
    decimal NewPrice, Guid ApprovedBy, DateTimeOffset OccurredAt);

public sealed record PricingPromotionCreated(Guid TenantId, Guid PromotionId, string Code, DateTimeOffset OccurredAt,
    string? Name = null, string? PromotionType = null, DateTimeOffset? StartsAt = null,
    DateTimeOffset? EndsAt = null, string? Status = null,
    // Slice 11 S-E9.7 rule fields for the POS pack (trailing, back-compatible).
    decimal? PercentOff = null, decimal? ThresholdAmount = null, decimal? AmountOff = null,
    decimal? BuyQty = null, decimal? GetQty = null, Guid? RuleSkuId = null, bool Stackable = false);

/// <summary>
/// Event contracts published by the Identity service (and consumed by other
/// services through the outbox). Records only — no behaviour, no dependencies.
/// </summary>
public sealed record IdentityTenantCreated(Guid TenantId, string Code, string Name, DateTimeOffset OccurredAt);

public sealed record IdentityUserCreated(Guid TenantId, Guid UserId, string Email, DateTimeOffset OccurredAt);

public sealed record IdentityUserDeactivated(Guid TenantId, Guid UserId, DateTimeOffset OccurredAt);

// Slice A additive: user reactivate (inverse of deactivation).
public sealed record IdentityUserReactivated(Guid TenantId, Guid UserId, DateTimeOffset OccurredAt);

public sealed record IdentityRoleCreated(Guid TenantId, Guid RoleId, string Code, DateTimeOffset OccurredAt);

public sealed record IdentityRolePermissionsChanged(Guid TenantId, Guid RoleId, DateTimeOffset OccurredAt);

public sealed record IdentityUserRolesChanged(Guid TenantId, Guid UserId, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the Procurement service (port 5004).
/// ProcurementGoodsReceived carries the accepted lines so Inventory can post
/// stock without a follow-up read; ProcurementSupplierReturnCompleted carries
/// the returned quantity and the GRN's store (copied onto the return at
/// create, integration pass §8 L11, 2026-12-19) for the same reason — the
/// goods leave exactly the store the GRN posted them into. Invoice events are
/// Finance's trigger for payables: matched at match time, approved when a
/// person authorises payment.
/// </summary>
public sealed record ProcurementPurchaseOrderCreated(Guid TenantId, Guid PurchaseOrderId,
    string PoNumber, Guid SupplierId, decimal TotalAmount, DateTimeOffset OccurredAt);

public sealed record ProcurementPurchaseOrderApproved(Guid TenantId, Guid PurchaseOrderId,
    string PoNumber, Guid ApprovedBy, DateTimeOffset OccurredAt);

public sealed record ProcurementGoodsReceivedLineItem(Guid SkuId, Guid PurchaseOrderLineId,
    decimal QtyAccepted, Guid? BatchId, decimal? UnitCost = null); // Slice 8: PO unit cost feeds WAC valuation

public sealed record ProcurementGoodsReceived(Guid TenantId, Guid GoodsReceiptId, string GrnNumber,
    Guid PurchaseOrderId, Guid StoreId, IReadOnlyList<ProcurementGoodsReceivedLineItem> Lines,
    DateTimeOffset OccurredAt);

public sealed record ProcurementInvoiceMatched(Guid TenantId, Guid InvoiceId, string InvoiceNumber,
    Guid PurchaseOrderId, Guid GoodsReceiptId, decimal VarianceAmount, DateTimeOffset OccurredAt);

public sealed record ProcurementInvoiceMismatch(Guid TenantId, Guid InvoiceId, string InvoiceNumber,
    Guid PurchaseOrderId, Guid GoodsReceiptId, decimal VarianceAmount, DateTimeOffset OccurredAt);

/// <summary>Slice 12 (S-E10.10): trailing supplier/tax/date fields let Finance
/// create the payable and GST claim ITC without a follow-up read. Amount is the
/// invoice total including TaxAmount. Older payloads carry nulls and the
/// consumers case them in their failed/mismatch queues, never guess.</summary>
public sealed record ProcurementInvoiceApproved(Guid TenantId, Guid InvoiceId, string InvoiceNumber,
    decimal Amount, DateTimeOffset OccurredAt, Guid? SupplierId = null,
    decimal? TaxAmount = null, DateOnly? InvoiceDate = null,
    string? SupplierGstin = null, decimal? CgstAmount = null,
    decimal? SgstAmount = null, decimal? IgstAmount = null);

public sealed record ProcurementSupplierReturnCompleted(Guid TenantId, Guid SupplierReturnId,
    Guid GoodsReceiptId, Guid StoreId, Guid SkuId, decimal Qty, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the Production service (port 5005).
/// ProductionReceiptPosted carries the full posting (work order, finished SKU,
/// quantity, batch) so Inventory can post stock without a follow-up read — the
/// same shape as ProcurementGoodsReceived, but a receipt is a single finished
/// SKU, so there is no line-items list. ProductionRawMaterialIssued is the
/// matching stock-out signal: Inventory decrements raw stock on it. Work-order
/// events are Planning's trigger for replenishment follow-up; a completed order
/// is emitted on completion, whether full or accepted-short.
/// </summary>
public sealed record ProductionBomCreated(Guid TenantId, Guid BomId, Guid FgSkuId,
    int Version, DateTimeOffset OccurredAt);

public sealed record ProductionWorkOrderCreated(Guid TenantId, Guid WorkOrderId, string WoNumber,
    Guid FgSkuId, decimal QtyPlanned, DateTimeOffset OccurredAt);

public sealed record ProductionWorkOrderReleased(Guid TenantId, Guid WorkOrderId,
    string WoNumber, DateTimeOffset OccurredAt);

public sealed record ProductionWorkOrderCompleted(Guid TenantId, Guid WorkOrderId, string WoNumber,
    Guid FgSkuId, decimal QtyProduced, DateTimeOffset OccurredAt);

public sealed record ProductionRawMaterialIssued(Guid TenantId, Guid RawMaterialIssueId,
    Guid WorkOrderId, Guid StoreId, Guid RawSkuId, decimal QtyIssued, DateTimeOffset OccurredAt);

public sealed record ProductionReceiptPosted(Guid TenantId, Guid ProductionReceiptId,
    Guid WorkOrderId, Guid StoreId, Guid FgSkuId, decimal QtyReceived, Guid? BatchId, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the Inventory service (port 5006).
/// The ledger is quantities only, so every event carries quantities, never
/// money. StockReceived is emitted per posting (one per GRN line, one per
/// production receipt); StockAdjusted covers both approved manual adjustments
/// (AdjustmentId set) and cycle-count variances (AdjustmentId null, reason
/// "CYCLE_COUNT"). Reservation events are the channels' signal: created when
/// a hold is taken, released when it is given up or expires, consumed when
/// the sale takes the stock physically.
/// </summary>
public sealed record InventoryStockReceived(Guid TenantId, Guid SkuId, Guid StoreId,
    decimal Qty, string DocumentType, Guid DocumentId, DateTimeOffset OccurredAt);

public sealed record InventoryStockAdjusted(Guid TenantId, Guid? AdjustmentId, Guid SkuId,
    Guid StoreId, decimal QtyDelta, string ReasonCode, DateTimeOffset OccurredAt);

public sealed record InventoryReservationCreated(Guid TenantId, Guid ReservationId,
    Guid SkuId, Guid StoreId, string SourceType, Guid SourceId, decimal Qty,
    DateTimeOffset OccurredAt);

public sealed record InventoryReservationReleased(Guid TenantId, Guid ReservationId,
    Guid SkuId, Guid StoreId, decimal Qty, DateTimeOffset OccurredAt);

public sealed record InventoryReservationConsumed(Guid TenantId, Guid ReservationId,
    Guid SkuId, Guid StoreId, string SourceType, Guid SourceId, decimal Qty,
    DateTimeOffset OccurredAt);

public sealed record InventoryTransferCompleted(Guid TenantId, Guid SkuId,
    Guid FromStoreId, Guid ToStoreId, decimal Qty, DateTimeOffset OccurredAt);

public sealed record InventoryStockQuarantined(Guid TenantId, Guid SkuId, Guid StoreId,
    decimal Qty, string? ReasonCode, DateTimeOffset OccurredAt);

public sealed record InventoryQuarantineReleased(Guid TenantId, Guid SkuId, Guid StoreId,
    decimal Qty, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the Warehouse service (port 5007).
/// Warehouse owns locations and the physical work — putaways, picks, and the
/// transfer document — not stock quantities (Inventory owns those), so the
/// events mark the work done: a warehouse created, a putaway completed (goods
/// are in their locations), a pick completed (goods collected, ready for
/// dispatch). The transfer events are the exception that carries quantities:
/// dispatch carries the sent lines and receipt the received lines
/// (integration pass §8 L12/L13, 2026-12-19) so Inventory can post the stock
/// out of the source store at dispatch and into the destination at receipt
/// without a follow-up read — the gap between the two is genuine in-transit
/// stock, and a short receipt leaves the difference in neither store until
/// Exceptions resolves it. DRAFT creation of a putaway, pick or transfer
/// emits nothing — it is internal until the work moves or completes.
/// </summary>
public sealed record WarehouseCreated(Guid TenantId, Guid WarehouseId, string Code,
    string Name, DateTimeOffset OccurredAt);

public sealed record WarehousePutawayCompleted(Guid TenantId, Guid PutawayId, Guid GrnId,
    Guid WarehouseId, DateTimeOffset OccurredAt);

public sealed record WarehousePickCompleted(Guid TenantId, Guid PickId, Guid OrderId,
    Guid WarehouseId, DateTimeOffset OccurredAt);

public sealed record WarehouseStockTransferDispatchedLineItem(Guid SkuId, decimal Qty);

public sealed record WarehouseStockTransferDispatched(Guid TenantId, Guid TransferId,
    string TransferNumber, Guid FromStoreId, Guid ToStoreId,
    IReadOnlyList<WarehouseStockTransferDispatchedLineItem> Lines, DateTimeOffset OccurredAt);

public sealed record WarehouseStockTransferReceivedLineItem(Guid SkuId, decimal QtyReceived);

public sealed record WarehouseStockTransferReceived(Guid TenantId, Guid TransferId,
    string TransferNumber, Guid FromStoreId, Guid ToStoreId,
    IReadOnlyList<WarehouseStockTransferReceivedLineItem> Lines, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the POS service (port 5008).
/// POS owns the till day and the sale: a day session opened/closed (the close
/// carries counted vs expected cash and the variance), a sale completed or
/// voided — both carrying the lines so Inventory can post the stock out (or
/// back, on a void) directly, with no reservation involved (POS creates
/// none; integration pass §5 L1 option (i), adopted 2026-12-19),
/// the same shape as ProcurementGoodsReceived. A DRAFT sale emits nothing.
/// Offline sync events mark the queue: a document synced, a conflict raised
/// for a person to resolve. The charged price on a completed sale never
/// changes, even if master prices do.
/// </summary>
/// <summary>Slice 10 Part A: trailing LineAmount (the charged line total)
/// lets the Customer loyalty consumer apply excluded-SKU earn rules
/// pro-rata; older payloads carry null and earn on the sale total.</summary>
/// <summary>Slice 12: trailing tax snapshot per line (HSN, rate, taxable value,
/// CGST/SGST/IGST/cess as charged) so Finance/GST post from the snapshot,
/// never recompute or accept a caller-stated split downstream.</summary>
public sealed record PosSaleLineItem(Guid SkuId, decimal Qty, Guid? BatchId,
    decimal? LineAmount = null, string? HsnCode = null, decimal? TaxRate = null,
    decimal? TaxableValue = null, decimal? CgstAmount = null,
    decimal? SgstAmount = null, decimal? IgstAmount = null,
    decimal? CessAmount = null);

/// <summary>Slice 12: one tender leg of a completed sale (method + amount as
/// captured). Finance maps CASH to cash book, CARD/UPI/BANK to bank clearing,
/// CREDIT to udhaar receivable, POINTS/COUPON/GIFT_CARD to their subledgers.</summary>
public sealed record PosTenderItem(string Method, decimal Amount, string? Reference = null);

public sealed record PosDaySessionOpened(Guid TenantId, Guid DaySessionId, Guid StoreId,
    Guid TillId, decimal OpeningCash, DateTimeOffset OccurredAt);

public sealed record PosDaySessionClosed(Guid TenantId, Guid DaySessionId, Guid StoreId,
    Guid TillId, decimal ClosingCash, decimal ExpectedCash, decimal Variance,
    DateTimeOffset OccurredAt);

/// <summary>Slice 10 Part A (D-3 phone-first identity, frozen by Babi
/// 2026-12-20): trailing CustomerId/TaxTotal let the Customer service earn
/// loyalty points on a sale attached to an identified customer (walk-in
/// sales carry null and earn nothing). Optional trailing fields — older
/// payloads still deserialize.</summary>
public sealed record PosSaleCompleted(Guid TenantId, Guid SaleId, string InvoiceNumber,
    Guid StoreId, Guid TillId, Guid DaySessionId, decimal GrandTotal,
    IReadOnlyList<PosSaleLineItem> Lines, DateTimeOffset OccurredAt,
    Guid? CustomerId = null, decimal? TaxTotal = null,
    IReadOnlyList<PosTenderItem>? Tenders = null, decimal? TaxableTotal = null,
    decimal? CgstAmount = null, decimal? SgstAmount = null,
    decimal? IgstAmount = null, decimal? CessAmount = null,
    decimal? DiscountTotal = null, string? PlaceOfSupply = null);

public sealed record PosSaleVoided(Guid TenantId, Guid SaleId, string InvoiceNumber,
    Guid StoreId, decimal GrandTotal, IReadOnlyList<PosSaleLineItem> Lines,
    DateTimeOffset OccurredAt, Guid? CustomerId = null);

/// <summary>Slice 10 Part B (S-E13.5): a walk-in COMPLETED sale attached to
/// an identified customer after the sale (manager permission + audit in POS).
/// Carries the same earn inputs as PosSaleCompleted so Customer can earn
/// retroactively exactly once (its own inbox key — the walk-in completion
/// was already consumed with no customer). Attach-after only fills a null
/// customer; it never moves a sale between customers.</summary>
public sealed record PosSaleCustomerAttached(Guid TenantId, Guid SaleId,
    string InvoiceNumber, Guid StoreId, Guid TillId, decimal GrandTotal,
    IReadOnlyList<PosSaleLineItem> Lines, DateTimeOffset OccurredAt,
    Guid CustomerId, decimal? TaxTotal = null);

public sealed record PosOfflineSyncCompleted(Guid TenantId, Guid QueueId, string DocumentType,
    Guid DocumentId, DateTimeOffset OccurredAt);

/// <summary>Slice 5 (S-E4.3): trailing fields carry the typed conflict so
/// the Exceptions service can open a human case without a follow-up read.
/// Older payloads still deserialize (optional trailing fields).</summary>
public sealed record PosSyncConflictRaised(Guid TenantId, Guid ConflictId, string DocumentType,
    Guid DocumentId, DateTimeOffset OccurredAt,
    string? ConflictType = null, Guid? StoreId = null, Guid? TillId = null,
    Guid? DeviceId = null, Guid? SaleId = null, string? Detail = null);

/// <summary>One scanned line of an offline handheld document (Slice 7):
/// SKU + quantity in base units (pack multiplier already applied on the
/// device), batch when captured, and the owning document's line id when
/// the scan was against one (PO line / pick line).</summary>
public sealed record PosOfflineDocumentLineItem(Guid SkuId, decimal Qty,
    Guid? BatchId = null, Guid? ReferenceLineId = null,
    Guid? LocationId = null, string? CartonCode = null);

/// <summary>An offline non-sale document (return/count/receive/pick/
/// scan-deduct) ingested exactly once (S-E4.5); the owning service posts
/// it. Slice 7 enriches the event with the scanned lines + operator so
/// Inventory/Procurement/Warehouse consumers post without a follow-up
/// read (optional trailing fields — older payloads still deserialize,
/// and a line-less COUNT/RECEIVE/PICK is refused by its consumer, never
/// guessed).</summary>
public sealed record PosOfflineDocumentIngested(Guid TenantId, Guid IngestionId,
    Guid DeviceId, Guid StoreId, string DocumentType, Guid ClientDocumentId,
    long DeviceSequence, decimal GrandTotal, string? Reference,
    DateTimeOffset OccurredAt,
    IReadOnlyList<PosOfflineDocumentLineItem>? Lines = null,
    Guid? OperatorId = null);

/// <summary>
/// Event contracts published by the Orders service (port 5009).
/// Orders owns the multi-channel order: the channel and B2B customer masters,
/// the order and its fulfilments and deliveries. A DRAFT order emits nothing.
/// The credit gate is the gate: <c>OrderCreditChecked</c> records the credit
/// decision for a B2B order (B2B-7001 blocked, B2B-7002 approved), and only
/// an APPROVED check lets the order confirm. Confirmation carries the lines
/// so Inventory can reserve the stock without a follow-up read, and
/// cancellation carries them so the reservation is released. Dispatch is the
/// point stock leaves: it carries the lines so Inventory can consume the
/// reservation. A delivery completing marks the order delivered.
/// </summary>
public sealed record OrderLineItem(Guid SkuId, decimal Qty);

public sealed record ChannelCreated(Guid TenantId, Guid ChannelId, string Code,
    string Name, DateTimeOffset OccurredAt);

public sealed record B2bCustomerCreated(Guid TenantId, Guid B2bCustomerId,
    string Name, decimal CreditLimit, DateTimeOffset OccurredAt);

public sealed record OrderCreditChecked(Guid TenantId, Guid OrderId, Guid B2bCustomerId,
    decimal RequestedAmount, string Result, DateTimeOffset OccurredAt);

/// <summary>
/// StoreId is the fulfilling store, decided by confirm time: Orders refuses
/// to confirm an order without one (integration pass §4(a), adopted
/// 2026-12-19), so Inventory can reserve against a real store, never a guess.
/// </summary>
public sealed record OrderConfirmed(Guid TenantId, Guid OrderId, string OrderNumber,
    Guid ChannelId, Guid StoreId, Guid? B2bCustomerId, decimal TotalAmount,
    IReadOnlyList<OrderLineItem> Lines, DateTimeOffset OccurredAt);

/// <summary>
/// WasConfirmed tells Inventory whether a reservation exists to release:
/// a DRAFT cancel was never confirmed, so no reservation was ever created
/// and the release leg is a no-op; a confirmed cancel must find and release
/// the ACTIVE reservations, and finding none is an error to retry, not a
/// skip (integration pass §5 L4, adopted 2026-12-19).
/// </summary>
public sealed record OrderCancelled(Guid TenantId, Guid OrderId, string OrderNumber,
    Guid? B2bCustomerId, bool WasConfirmed, IReadOnlyList<OrderLineItem> Lines,
    DateTimeOffset OccurredAt,
    // Slice A trailing: storefront loyalty restore on cancel.
    Guid? CustomerId = null, int LoyaltyPointsRedeemed = 0);

public sealed record OrderFulfilmentDispatched(Guid TenantId, Guid FulfilmentId,
    Guid OrderId, Guid? WarehouseId, IReadOnlyList<OrderLineItem> Lines,
    DateTimeOffset OccurredAt);

public sealed record OrderDelivered(Guid TenantId, Guid OrderId, Guid FulfilmentId,
    Guid DeliveryId, string Courier, string? TrackingNumber,
    DateTimeOffset OccurredAt);

// Slice 9 (E7) billing/delivery/POD/settlement events. Payloads are complete
// statements (no follow-up read): invoice totals for Finance/GST, POD
// evidence summary, RTO/refusal lines for the Inventory stock leg
// (post IN + quarantine, same shape as returns L6), COD/settlement money.
public sealed record OrderInvoiceIssued(Guid TenantId, Guid InvoiceId, Guid OrderId,
    string InvoiceNumber, Guid? StoreId, decimal GoodsTotal, decimal TaxableAmount,
    decimal CgstAmount, decimal SgstAmount, decimal IgstAmount,
    decimal DeliveryCharge, decimal CodFee, decimal GrandTotal,
    string PaymentMode, DateTimeOffset OccurredAt);

public sealed record OrderDeliveryOutForDelivery(Guid TenantId, Guid DeliveryId,
    Guid OrderId, Guid FulfilmentId, string? RiderName, int AttemptCount,
    DateTimeOffset OccurredAt);

public sealed record OrderDeliveryFailed(Guid TenantId, Guid DeliveryId, Guid OrderId,
    string? Reason, int AttemptCount, DateTimeOffset? NextAttemptAt,
    DateTimeOffset OccurredAt);

public sealed record OrderDeliveryPartiallyDelivered(Guid TenantId, Guid DeliveryId,
    Guid OrderId, decimal DeliveredValue, decimal RefundAmount,
    IReadOnlyList<OrderLineItem> RefusedOrDamagedLines, Guid StoreId,
    DateTimeOffset OccurredAt);

/// <summary>RTO goods physically back at the fulfilling store: Inventory posts IN + quarantine.</summary>
public sealed record OrderDeliveryRtoReceived(Guid TenantId, Guid DeliveryId, Guid OrderId,
    Guid StoreId, IReadOnlyList<OrderLineItem> Lines, DateTimeOffset OccurredAt);

public sealed record OrderCodCollected(Guid TenantId, Guid CodCollectionId, Guid DeliveryId,
    Guid OrderId, decimal AmountDue, decimal AmountCollected, string Status,
    DateTimeOffset OccurredAt);

public sealed record CourierSettlementApproved(Guid TenantId, Guid SettlementId,
    string Courier, decimal ExpectedAmount, decimal RemittedAmount,
    decimal ShortageAmount, decimal CourierChargePayable, DateTimeOffset OccurredAt);

public sealed record ReturnsPickupReceived(Guid TenantId, Guid PickupId, Guid OrderId,
    Guid? ReturnId, string PickupType, DateTimeOffset OccurredAt);


/// <summary>
/// Event contracts published by the Returns service (port 5010).
/// Returns owns the return document: goods come back against a POS sale or an
/// order, sit in quarantine until inspected, and leave through exactly one
/// outcome — restocked, exchanged, refunded or disposed. The line record
/// carries the full disposition of each line (returned / restocked / disposed
/// plus the inspected condition) so every event that carries lines is a
/// complete statement of what happened to the goods: ReturnReceived carries
/// the quantities as received (restocked/disposed zero) so Inventory can
/// post them back in and quarantine them (integration pass L6);
/// ReturnRestocked and ReturnDisposed carry the final quantities, so
/// Inventory can release the restocked portion and write the disposed
/// portion off without a follow-up read (L7/L8 — a mixed 7-restocked /
/// 3-disposed return emits only ReturnRestocked, carrying both quantities).
/// ReturnExchanged and ReturnRefunded also carry the final returned lines
/// (L9/L10, added 2026-12-19): exchange and refund are single outcomes, so
/// without the lines the quarantined goods could never leave quarantine —
/// the publishers guard every line fully accounted
/// (restocked + disposed = returned) before emitting, exactly as
/// MarkRestocked does, and Inventory applies the same disposition
/// movements as L7 (L9 additionally posts the replacement out). StoreId is
/// non-nullable on every event: the receiving store is required at receipt
/// (the goods are physically in exactly one store; §7.2 option (a),
/// adopted 2026-12-19), so a consumer never guesses it. ReturnReceived is
/// also the event POS consumes to mark the original sale RETURNED and
/// accumulate returned quantity per sale line (consumer built 2026-12-19,
/// S-E1.8 — the sale is returned whatever the outcome; only POS_SALE
/// sources are POS's, ORDER returns ack as a no-op there).
/// ReturnRefunded is the event Finance settles against; its Amount is
/// capped in Returns against the ReturnedValue snapshot stored on the
/// return lines at receipt, not a caller-declared value. No event on
/// close: closing is bookkeeping, like Orders' close.
/// </summary>
public sealed record ReturnLineItem(Guid SkuId, decimal QtyReturned, decimal QtyRestocked,
    decimal QtyDisposed, string Condition);

/// <summary>Slice 10 Part B: trailing CustomerId/CustomerPhone link the
/// return to the phone-first customer captured at receipt (optional —
/// older payloads still deserialize).</summary>
public sealed record ReturnReceived(Guid TenantId, Guid ReturnId, string ReturnNumber,
    string SourceType, Guid SourceId, Guid StoreId,
    IReadOnlyList<ReturnLineItem> Lines, DateTimeOffset OccurredAt,
    Guid? CustomerId = null, string? CustomerPhone = null);

/// <summary>Slice A: return cancelled before any outcome; Inventory
/// releases the quarantine hold and posts the goods back out.</summary>
public sealed record ReturnCancelled(Guid TenantId, Guid ReturnId, string ReturnNumber,
    string SourceType, Guid SourceId, Guid StoreId,
    IReadOnlyList<ReturnLineItem> Lines, DateTimeOffset OccurredAt);

public sealed record ReturnInspected(Guid TenantId, Guid ReturnId, Guid InspectionId,
    Guid Inspector, string Result, DateTimeOffset OccurredAt);

public sealed record ReturnRestocked(Guid TenantId, Guid ReturnId, string ReturnNumber,
    string SourceType, Guid SourceId, Guid StoreId,
    IReadOnlyList<ReturnLineItem> Lines, DateTimeOffset OccurredAt);

public sealed record ReturnDisposed(Guid TenantId, Guid ReturnId, string ReturnNumber,
    string SourceType, Guid SourceId, Guid StoreId,
    IReadOnlyList<ReturnLineItem> Lines, DateTimeOffset OccurredAt);

/// <summary>Slice 10 Part A: trailing CustomerId lets the Customer service
/// claw back loyalty points proportionally on a refund (the earn base is
/// read from its own earn transaction for SourceId, never guessed).</summary>
/// <summary>Slice 12 (S-E10.11/S-E10.12): trailing tax reversal computed in
/// Returns from the tax snapshot stored on the return lines at receipt,
/// pro-rated by refund amount over stored ReturnedValue — never declared by
/// the refund caller. Null on older payloads: GST cases it, never guesses.</summary>
public sealed record ReturnRefunded(Guid TenantId, Guid ReturnId, Guid RefundId,
    string SourceType, Guid SourceId, Guid StoreId, decimal Amount, string Method,
    IReadOnlyList<ReturnLineItem> Lines, DateTimeOffset OccurredAt,
    Guid? CustomerId = null, decimal? TaxableValue = null,
    decimal? CgstAmount = null, decimal? SgstAmount = null,
    decimal? IgstAmount = null, decimal? CessAmount = null);

public sealed record ReturnExchanged(Guid TenantId, Guid ReturnId, Guid ExchangeId,
    string SourceType, Guid SourceId, Guid StoreId, Guid NewSkuId, decimal Qty,
    decimal PriceDifference, IReadOnlyList<ReturnLineItem> Lines,
    DateTimeOffset OccurredAt, Guid? CustomerId = null,
    string? CustomerPhone = null);

/// <summary>
/// Event contracts published by the Customer service (port 5011).
/// Customer owns the retail (B2C) customer master and the loyalty programme.
/// Slice 10 Part A (2026-12-20): D-3 is FROZEN by Babi — PHONE-FIRST
/// identity, the normalised mobile number is the customer identity key,
/// unique per tenant. The service now consumes PosSaleCompleted (earn),
/// PosSaleVoided (clawback + redeem/coupon/udhaar reversal) and
/// ReturnRefunded (proportional clawback) with inbox idempotency, and
/// publishes merge/erase/consent, points clawback/expiry, the loyalty
/// liability feed for Finance (Slice 12), coupon and udhaar (customer
/// credit) events. Points changes are always a balance mutation plus an
/// append-only transaction row in the same unit of work; the tier is
/// recomputed from the thresholds after every change. CustomerCreated
/// carries the full normalised phone: this is the internal platform bus
/// only — consumers must not log it unmasked or forward it externally.
/// </summary>
public sealed record CustomerCreated(Guid TenantId, Guid CustomerId, string Code,
    string FullName, DateTimeOffset OccurredAt,
    string? Phone = null, bool? MarketingConsent = null);

/// <summary>Slice 10 Part B: profile/status change (name, phone, ACTIVE/
/// INACTIVE) so the POS device pack stays current. Internal bus only —
/// phone must not be logged unmasked or forwarded externally.</summary>
public sealed record CustomerUpdated(Guid TenantId, Guid CustomerId, string Code,
    string FullName, string Status, DateTimeOffset OccurredAt,
    string? Phone = null, bool? MarketingConsent = null);

/// <summary>Slice 10 Part B device-pack snapshot (privacy-scoped till
/// fields ONLY: phone, name, tier, points balance, udhaar limit/balance,
/// consent flag, status — no addresses/email/PII beyond till need).
/// Emitted by the republish/bootstrap endpoint and on merge (survivor);
/// POS upserts it into the master pack CUSTOMER scope. MergedIntoCustomerId
/// set = tombstone with survivor pointer; IsErased = delete tombstone.</summary>
public sealed record CustomerTillSnapshotChanged(Guid TenantId, Guid CustomerId,
    string? Phone, string FullName, string? Tier, int PointsBalance,
    decimal UdhaarLimit, decimal UdhaarBalance, bool MarketingConsent,
    string Status, DateTimeOffset OccurredAt,
    Guid? MergedIntoCustomerId = null, bool IsErased = false);

/// <summary>Loser merged into survivor; points/addresses/history preserved,
/// loser deactivated with a merged_into pointer. History refs to the loser
/// id resolve through SurvivorCustomerId.</summary>
public sealed record CustomerMerged(Guid TenantId, Guid LoserCustomerId,
    Guid SurvivorCustomerId, int PointsMoved, DateTimeOffset OccurredAt);

/// <summary>Privacy erase: PII anonymised, phone tombstoned (re-register
/// possible); financial/loyalty ledger rows are kept, de-identified.</summary>
public sealed record CustomerErased(Guid TenantId, Guid CustomerId,
    DateTimeOffset OccurredAt);

public sealed record CustomerConsentChanged(Guid TenantId, Guid CustomerId,
    bool MarketingConsent, string? Source, DateTimeOffset OccurredAt);

public sealed record LoyaltyAccountCreated(Guid TenantId, Guid CustomerId,
    Guid LoyaltyAccountId, DateTimeOffset OccurredAt);

public sealed record LoyaltyPointsEarned(Guid TenantId, Guid CustomerId,
    Guid LoyaltyAccountId, Guid? SaleId, int Points, int Balance,
    DateTimeOffset OccurredAt);

public sealed record LoyaltyPointsRedeemed(Guid TenantId, Guid CustomerId,
    Guid LoyaltyAccountId, Guid? SaleId, int Points, int Balance,
    DateTimeOffset OccurredAt);

public sealed record LoyaltyPointsAdjusted(Guid TenantId, Guid CustomerId,
    Guid LoyaltyAccountId, Guid? SaleId, int PointsDelta, int Balance,
    DateTimeOffset OccurredAt);

public sealed record LoyaltyTierChanged(Guid TenantId, Guid CustomerId,
    Guid LoyaltyAccountId, string? OldTier, string? NewTier, int PointsBalance,
    DateTimeOffset OccurredAt);

/// <summary>Points clawed back on void/refund. ShortfallPoints is the part
/// that could not be deducted (already spent): it is recorded as a points
/// debt on the account, offset by future earns — never silently dropped
/// and the balance never goes below zero.</summary>
public sealed record LoyaltyPointsClawedBack(Guid TenantId, Guid CustomerId,
    Guid LoyaltyAccountId, Guid? SaleId, int PointsDeducted, int ShortfallPoints,
    int Balance, DateTimeOffset OccurredAt);

public sealed record LoyaltyPointsExpired(Guid TenantId, Guid CustomerId,
    Guid LoyaltyAccountId, int Points, int Balance, DateTimeOffset OccurredAt);

/// <summary>Liability feed for Finance (Slice 12 posting consumer): total
/// outstanding points for the tenant and their rupee value at the
/// configured point value, as of the snapshot. Emitted by the expiry
/// worker sweep and on demand.</summary>
public sealed record LoyaltyLiabilityReported(Guid TenantId, long OutstandingPoints,
    decimal PointValueRupees, decimal LiabilityRupees, DateTimeOffset AsOf);

/// <summary>Coupons issued to a campaign segment (batch fact; per-coupon
/// state lives in Customer and is validated at the till through its API).
/// No notification is sent — issuance records a placeholder intent only
/// until a messaging vendor is frozen (Integration, Slice 14).</summary>
public sealed record CouponsIssued(Guid TenantId, Guid CampaignId, int CouponCount,
    DateTimeOffset OccurredAt);

public sealed record CouponRedeemed(Guid TenantId, Guid CouponId, Guid CampaignId,
    Guid CustomerId, Guid? SaleId, decimal DiscountAmount, DateTimeOffset OccurredAt);

/// <summary>Udhaar (customer credit) facts. The credit account and its
/// limit live in Customer; the Finance receivable posting is Slice 12.</summary>
public sealed record CustomerCreditLimitChanged(Guid TenantId, Guid CustomerId,
    decimal CreditLimit, DateTimeOffset OccurredAt);

public sealed record CustomerCreditDebited(Guid TenantId, Guid CustomerId,
    Guid? SaleId, decimal Amount, decimal BalanceDue, DateTimeOffset OccurredAt);

public sealed record CustomerCreditRepaid(Guid TenantId, Guid CustomerId,
    decimal Amount, decimal BalanceDue, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the Finance service (port 5012).
/// Finance owns the money side: the GL structure (D-4, built-in GL vs
/// external accounting, is deferred to Phase 5/6 entry — the chart of
/// accounts and journal are structure only, no integration invented),
/// payables and receivables, payments, settlements, bank accounts and
/// budgets. Inventory's ledger is quantities-only; Finance's journal is
/// money-only; the two never mix in one row. A journal entry is
/// append-only once posted: it is never edited or deleted, and a
/// correction is a new reversing entry with SourceType "JOURNAL_REVERSAL"
/// and SourceId = the original entry id. JournalEntryPosted carries the
/// totals so a downstream consumer (Reporting, GST) can read the money
/// leg without a follow-up read. PaymentRecorded carries the parent
/// payable/receivable id and the outstanding balance after the payment.
/// Settlement completion is a recorded decision, not a computed proof —
/// the DDL gives settlements no line items. A budget is a planning figure
/// only; no enforcement is invented. Finance has no consumers: the money
/// legs arrive through this API by operator/system calls, not by inbound
/// events — a consumer on Procurement's InvoiceMatched, Orders'
/// OrderConfirmed or POS's PosSaleCompleted would need the posting rules
/// (which GL accounts each event hits), and the chart of accounts is
/// structure only until the Phase 6 freeze, so none is invented here.
/// </summary>
public sealed record GlAccountCreated(Guid TenantId, Guid GlAccountId, string Code,
    string Name, string AccountType, DateTimeOffset OccurredAt);

public sealed record JournalEntryPosted(Guid TenantId, Guid JournalEntryId,
    string SourceType, Guid? SourceId, decimal TotalDebit, decimal TotalCredit,
    DateTimeOffset OccurredAt);

public sealed record JournalEntryReversed(Guid TenantId, Guid JournalEntryId,
    string SourceType, Guid? SourceId, DateTimeOffset OccurredAt);

public sealed record PayableCreated(Guid TenantId, Guid PayableId, Guid SupplierId,
    Guid InvoiceId, decimal Amount, DateOnly DueDate, DateTimeOffset OccurredAt);

public sealed record ReceivableCreated(Guid TenantId, Guid ReceivableId,
    Guid? B2bCustomerId, Guid? OrderId, decimal Amount, DateOnly DueDate,
    DateTimeOffset OccurredAt);

public sealed record PaymentRecorded(Guid TenantId, Guid PaymentId, Guid? PayableId,
    Guid? ReceivableId, decimal Amount, string Method, string? Reference,
    decimal OutstandingAfter, DateTimeOffset OccurredAt);

public sealed record SettlementCompleted(Guid TenantId, Guid SettlementId,
    DateOnly SettlementDate, string Method, decimal Amount,
    DateTimeOffset OccurredAt);

public sealed record BankAccountCreated(Guid TenantId, Guid BankAccountId,
    string BankName, string AccountNumberMasked, DateTimeOffset OccurredAt);

public sealed record BudgetApproved(Guid TenantId, Guid BudgetId, string FiscalYear,
    string Module, decimal Amount, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the GST service (port 5013).
/// GST owns the tax-compliance side: return filings, e-invoices, e-way
/// bills, the GST ledger, ITC claims and reconciliation runs. The GST
/// ledger is money-adjacent but NOT the Finance journal — it records tax
/// amounts per the DDL (CGST/SGST/IGST and ITC claimed per document); it
/// does not re-post Finance entries, and the Finance journal never carries
/// tax splits. No slab rates or HSN codes are seeded or invented: the
/// sql/13 header says they come from the master-data freeze, so nothing
/// here computes a tax amount — the ledger records what the operator or
/// the calling system states. E-invoice and e-way bill generation against
/// government portals is an external integration, placeholders only (no
/// live portal calls, per Babi's standing decision) — this service
/// records the documents and their statuses. There is no APPROVED state
/// for ITC claims in the DDL, so no approval event is invented: a claim
/// is CLAIMED or REVERSED. A reconciliation is a recorded decision, not a
/// computed proof — the DDL gives it no line items and no matching rule,
/// so no matching algorithm is invented. GstFilingSubmitted carries the
/// filed-at stamp; ItcClaimed carries the amount so a downstream
/// consumer can read the claim without a follow-up read. GST has no
/// consumers: the tax legs arrive through this API by operator/system
/// calls, not by inbound events — a consumer on Finance's
/// JournalEntryPosted or POS's PosSaleCompleted would need the
/// tax-computation rules (which rate applies to which document, and how
/// the CGST/SGST/IGST split is decided), and the DDL carries no rate
/// table, no HSN-rate mapping and no place-of-supply rule, so none is
/// invented here.
/// </summary>
public sealed record GstFilingCreated(Guid TenantId, Guid GstFilingId,
    string ReturnType, string Period, DateTimeOffset OccurredAt);

public sealed record GstFilingSubmitted(Guid TenantId, Guid GstFilingId,
    string ReturnType, string Period, DateTimeOffset FiledAt,
    DateTimeOffset OccurredAt);

public sealed record EInvoiceIssued(Guid TenantId, Guid EInvoiceId, Guid InvoiceId,
    string? Irn, DateTimeOffset OccurredAt);

public sealed record EInvoiceCancelled(Guid TenantId, Guid EInvoiceId, Guid InvoiceId,
    DateTimeOffset OccurredAt);

public sealed record EWayBillGenerated(Guid TenantId, Guid EWayBillId,
    string DocumentType, Guid DocumentId, string? EwbNumber,
    DateTimeOffset OccurredAt);

public sealed record EWayBillCancelled(Guid TenantId, Guid EWayBillId,
    string DocumentType, Guid DocumentId, DateTimeOffset OccurredAt);

public sealed record EWayBillExpired(Guid TenantId, Guid EWayBillId,
    string DocumentType, Guid DocumentId, DateTimeOffset OccurredAt);

public sealed record GstLedgerEntryRecorded(Guid TenantId, Guid GstLedgerEntryId,
    string DocumentType, Guid DocumentId, decimal Cgst, decimal Sgst, decimal Igst,
    decimal ItcClaimed, string Period, DateTimeOffset OccurredAt);

public sealed record ItcClaimed(Guid TenantId, Guid ItcClaimId,
    Guid SupplierInvoiceId, decimal ItcAmount, DateTimeOffset OccurredAt);

public sealed record ItcClaimReversed(Guid TenantId, Guid ItcClaimId,
    Guid SupplierInvoiceId, decimal ItcAmount, DateTimeOffset OccurredAt);

public sealed record ReconciliationCreated(Guid TenantId, Guid ReconciliationId,
    string ReconType, string Period, DateTimeOffset OccurredAt);

public sealed record ReconciliationMatched(Guid TenantId, Guid ReconciliationId,
    string ReconType, string Period, Guid? ResolvedBy, DateTimeOffset OccurredAt);

public sealed record ReconciliationDifferenceFound(Guid TenantId,
    Guid ReconciliationId, string ReconType, string Period,
    decimal DifferenceAmount, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the Planning service (port 5014).
/// Planning owns the planning side: plans, forecasts, forecast
/// evaluations, replenishment suggestions, OTB budgets and assortments.
/// No forecasting model is invented: a forecast is a quantity the caller
/// states, and the actual is recorded as the period's sales become known.
/// No replenishment algorithm is invented: a suggestion is a proposal a
/// person approves or rejects, and it never orders stock by itself —
/// approval creates a follow-on purchase order elsewhere, which this
/// service only records (ReplenishmentOrdered). A forecast evaluation
/// records the K47 measures (WAPE and Bias) as given — the aggregate
/// sums live outside the row, so no computation is invented here; the
/// evaluation carries the SKU, store and period so a downstream consumer
/// (Reporting) can read the accuracy without a follow-up read. An OTB
/// budget is a planning figure only — the DDL carries no cap, so none is
/// enforced. Planning has no consumers: actual quantities arrive through
/// this API via RecordActualQty, not by inbound events — a consumer on
/// POS's PosSaleCompleted or Inventory's InventoryStockAdjusted would
/// need the actuals-aggregation rule (how sales are bucketed into
/// per-SKU/store/period actuals and how returns are treated), and the
/// DDL carries no such rule, so none is invented here.
/// </summary>
public sealed record PlanCreated(Guid TenantId, Guid PlanId, string PlanType,
    string Period, Guid? StoreId, DateTimeOffset OccurredAt);

public sealed record PlanApproved(Guid TenantId, Guid PlanId, string PlanType,
    string Period, DateTimeOffset OccurredAt);

public sealed record ForecastRecorded(Guid TenantId, Guid ForecastId, Guid SkuId,
    Guid StoreId, string Period, decimal ForecastQty, DateTimeOffset OccurredAt);

public sealed record ForecastEvaluated(Guid TenantId, Guid ForecastEvaluationId,
    Guid ForecastId, Guid SkuId, Guid StoreId, string Period, decimal Wape,
    decimal Bias, DateTimeOffset OccurredAt);

public sealed record ReplenishmentSuggested(Guid TenantId,
    Guid ReplenishmentSuggestionId, Guid SkuId, Guid StoreId,
    decimal SuggestedQty, DateTimeOffset OccurredAt);

/// <summary>Slice A trailing linkage: SupplierId/SourceKind let
/// Procurement auto-draft a PO (human approval already happened in
/// Planning; the PO is DRAFT and still needs submit/approve).</summary>
public sealed record ReplenishmentApproved(Guid TenantId,
    Guid ReplenishmentSuggestionId, Guid SkuId, Guid StoreId,
    decimal SuggestedQty, Guid ApprovedBy, DateTimeOffset OccurredAt,
    Guid? SupplierId = null, string? SourceKind = null);

public sealed record ReplenishmentRejected(Guid TenantId,
    Guid ReplenishmentSuggestionId, Guid SkuId, Guid StoreId,
    DateTimeOffset OccurredAt);

public sealed record ReplenishmentOrdered(Guid TenantId,
    Guid ReplenishmentSuggestionId, Guid SkuId, Guid StoreId,
    decimal SuggestedQty, DateTimeOffset OccurredAt);

public sealed record OtbBudgetSet(Guid TenantId, Guid OtbBudgetId, string Period,
    Guid? CategoryId, decimal BudgetAmount, DateTimeOffset OccurredAt);

public sealed record OtbSpendingRecorded(Guid TenantId, Guid OtbBudgetId,
    string Period, decimal Amount, decimal SpentAmount, DateTimeOffset OccurredAt);

public sealed record AssortmentListed(Guid TenantId, Guid AssortmentId,
    Guid StoreId, Guid SkuId, DateOnly EffectiveFrom, DateTimeOffset OccurredAt);

public sealed record AssortmentDelisted(Guid TenantId, Guid AssortmentId,
    Guid StoreId, Guid SkuId, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the Exceptions service (port 5015).
/// Exceptions owns the exception side: anomaly events, human-owned
/// exception cases and their notes, AI recommendations with human
/// approval, and the append-only audit trail. The human-approval
/// non-negotiable lives here: an AI recommendation that would change
/// stock, price, payment or financial records is a proposal only — a
/// person's approval creates a follow-on document elsewhere, and the
/// recommendation itself never applies anything (AiRecommendationApproved
/// carries the approver so a downstream consumer can attribute the
/// decision; EXECUTED is recorded by the system that created the
/// follow-on document, through the MarkExecuted API). No detection rule
/// is invented: the rule code is a string the detector supplies, and the
/// anomaly payload is the detector's JSON document. No event is emitted
/// for starting an investigation (a working state, not a business event
/// for other services) and none for audit rows — an audit event IS the
/// record, and emitting an outbox event per audit row would be noise.
/// Anomalies arrive through this API from whatever detector raises them.
/// Slice 5 added Exceptions' first consumer (PosSyncConflictRaised ->
/// exception case): POS already typed the conflict, so no detection rule
/// is invented here. A consumer on Inventory/Planning events would still
/// need the detection rule itself, so none is invented.
/// </summary>
public sealed record AnomalyDetected(Guid TenantId, Guid AnomalyEventId,
    string RuleCode, string EntityType, Guid EntityId, string Severity,
    DateTimeOffset OccurredAt);

public sealed record AnomalyResolved(Guid TenantId, Guid AnomalyEventId,
    string RuleCode, string EntityType, Guid EntityId, string Severity,
    DateTimeOffset OccurredAt);

public sealed record AnomalyDismissed(Guid TenantId, Guid AnomalyEventId,
    string RuleCode, string EntityType, Guid EntityId, string Severity,
    DateTimeOffset OccurredAt);

public sealed record ExceptionCaseOpened(Guid TenantId, Guid ExceptionCaseId,
    string CaseNumber, string SourceType, Guid SourceId,
    DateTimeOffset OccurredAt);

public sealed record ExceptionCaseAssigned(Guid TenantId, Guid ExceptionCaseId,
    string CaseNumber, Guid AssignedTo, DateTimeOffset OccurredAt);

public sealed record ExceptionCaseResolved(Guid TenantId, Guid ExceptionCaseId,
    string CaseNumber, DateTimeOffset OccurredAt);

public sealed record ExceptionCaseClosed(Guid TenantId, Guid ExceptionCaseId,
    string CaseNumber, DateTimeOffset OccurredAt);

public sealed record CaseNoteAdded(Guid TenantId, Guid CaseNoteId,
    Guid ExceptionCaseId, Guid Author, DateTimeOffset OccurredAt);

public sealed record AiRecommendationMade(Guid TenantId, Guid AiRecommendationId,
    string RecommendationType, Guid EntityId, decimal? Confidence,
    DateTimeOffset OccurredAt);

public sealed record AiRecommendationApproved(Guid TenantId, Guid AiRecommendationId,
    string RecommendationType, Guid EntityId, Guid ApprovedBy,
    DateTimeOffset OccurredAt);

public sealed record AiRecommendationRejected(Guid TenantId, Guid AiRecommendationId,
    string RecommendationType, Guid EntityId, Guid RejectedBy, string? Reason,
    DateTimeOffset OccurredAt);

public sealed record AiRecommendationExecuted(Guid TenantId, Guid AiRecommendationId,
    string RecommendationType, Guid EntityId, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the Reporting service (port 5016).
/// Reporting owns the analytics store: the D8 KPI/report catalog as
/// seeded data, computed KPI values fed by consumers on the other
/// services' events, report snapshots computed from those values, and
/// dashboards with dashlets. A report snapshot is computed from the
/// values at the snapshot's own dimension level — a snapshot never
/// aggregates across dimension levels. A dashboard is a presentation
/// definition, not a domain document: creating one is a business event
/// (so the UX refresh and the future Python analytics layer can follow
/// it), but updating, deleting or reordering one emits nothing.
/// No other service consumes these events today; they exist for the UX
/// refresh and the future Python analytics layer (Babi's decision
/// 2026-12-04: anomaly detection, recommendation workflows, RAG search
/// and the NLP chatbot are planned later, Python-based — this service is
/// the data that layer will read).
/// </summary>
public sealed record ReportSnapshotComputed(Guid TenantId, Guid ReportSnapshotId,
    string ReportId, string Period, string Status, DateTimeOffset OccurredAt);

public sealed record DashboardCreated(Guid TenantId, Guid DashboardId, string Name,
    string OwnerType, string OwnerId, DateTimeOffset OccurredAt);

public sealed record DashletAdded(Guid TenantId, Guid DashletId, Guid DashboardId,
    string Title, string ChartType, DateTimeOffset OccurredAt);

/// <summary>
/// Event contracts published by the Integration service (port 5017).
/// Integration owns the external-integration records: the 7 external
/// points (payment gateway, marketplace/OMS, logistics/courier,
/// e-invoice/e-way, bank, SSO/identity, import/export) as registered
/// systems with caller-owned config, outbound webhook subscriptions with
/// recorded deliveries, and tracked import/export jobs. External
/// integrations stay as PLACEHOLDERS (Babi's decision 2026-12-04) — no
/// live vendor call is built here, interfaces + config only, vendors
/// configurable, none invented — so no event carries vendor behaviour:
/// a delivery event records a reported outcome, a job event records a
/// lifecycle move, and the actual HTTP dispatch is a swappable interface
/// (IWebhookDispatcher, log-only default) no handler calls yet.
/// Config edits and system/webhook status toggles emit nothing (working
/// state, the Exceptions precedent); creation of a job emits nothing —
/// the job starting is the business event. No other service consumes
/// these events today; they exist for the vendor adapters and the future
/// Python analytics layer.
/// </summary>
public sealed record ExternalSystemRegistered(Guid TenantId, Guid ExternalSystemId,
    string Code, string SystemType, DateTimeOffset OccurredAt);

public sealed record WebhookRegistered(Guid TenantId, Guid WebhookId,
    Guid ExternalSystemId, string EventType, DateTimeOffset OccurredAt);

public sealed record WebhookDeliveryRecorded(Guid TenantId, Guid WebhookDeliveryId,
    Guid WebhookId, string Status, DateTimeOffset OccurredAt);

public sealed record WebhookDeliveryDelivered(Guid TenantId, Guid WebhookDeliveryId,
    Guid WebhookId, DateTimeOffset OccurredAt);

public sealed record WebhookDeliveryFailed(Guid TenantId, Guid WebhookDeliveryId,
    Guid WebhookId, string? LastError, DateTimeOffset OccurredAt);

public sealed record ImportJobStarted(Guid TenantId, Guid ImportJobId,
    string Source, string EntityType, DateTimeOffset OccurredAt);

public sealed record ImportJobCompleted(Guid TenantId, Guid ImportJobId,
    string Source, string EntityType, int ProcessedRows, int FailedRows,
    DateTimeOffset OccurredAt);

public sealed record ImportJobFailed(Guid TenantId, Guid ImportJobId,
    string Source, string EntityType, DateTimeOffset OccurredAt);

public sealed record ExportJobStarted(Guid TenantId, Guid ExportJobId,
    string EntityType, DateTimeOffset OccurredAt);

public sealed record ExportJobCompleted(Guid TenantId, Guid ExportJobId,
    string EntityType, string? FileLocation, DateTimeOffset OccurredAt);

public sealed record ExportJobFailed(Guid TenantId, Guid ExportJobId,
    string EntityType, DateTimeOffset OccurredAt);

// Slice 11 domain-agnostic platform (E9). Config changes are events so other
// services can invalidate caches / re-evaluate flags; payloads carry the key
// and new value, never secrets (settings are operational config).
public sealed record PlatformConfigChanged(Guid TenantId, string EntityType, string EntityKey,
    string Action, DateTimeOffset OccurredAt, string? Value = null, Guid? StoreId = null);
public sealed record PlatformTemplateApplied(Guid TenantId, string TemplateCode, int TemplateVersion,
    DateTimeOffset OccurredAt);
public sealed record ApprovalRequested(Guid TenantId, Guid RequestId, string DocumentType,
    string DocumentId, decimal Amount, Guid RequestedBy, DateTimeOffset OccurredAt);
public sealed record ApprovalDecided(Guid TenantId, Guid RequestId, string DocumentType,
    string DocumentId, string Status, Guid ActorId, DateTimeOffset OccurredAt);

// ---------------------------------------------------------------------------
// Slice 12 (E10) — simple traditional finance + GST. D-4 FREEZE (Babi,
// 2026-12-20): built-in GL in Anaya Finance is the book of record; scope
// clarification (Babi, 2026-12-20, verbatim): "Rio, I want to keep it simple
// finance module, traditional we are not building accounting here." So these
// are day-book/register/subledger facts, not an accounting-product surface.
// Export to external accounting/CA remains an export concern, not the book.
// ---------------------------------------------------------------------------

/// <summary>COGS snapshot posted by Inventory (Slice 8 WAC) for Finance's
/// simple COGS summary/entry. CostKnown=false means unknown cost — Finance
/// cases it in the failed-posting queue, never posts a silent zero.</summary>
public sealed record InventoryCogsPosted(Guid TenantId, Guid CogsSnapshotId,
    Guid SkuId, Guid StoreId, string DocumentType, Guid DocumentId,
    decimal Qty, decimal UnitCost, decimal Amount, bool CostKnown,
    DateTimeOffset OccurredAt);

public sealed record FinanceExpenseRecorded(Guid TenantId, Guid ExpenseId,
    string Category, decimal Amount, string Method, DateOnly ExpenseDate,
    DateTimeOffset OccurredAt);

public sealed record GiftCardIssued(Guid TenantId, Guid GiftCardId, string Code,
    decimal Amount, DateTimeOffset OccurredAt);

public sealed record GiftCardRedeemed(Guid TenantId, Guid GiftCardId, string Code,
    decimal Amount, decimal BalanceAfter, DateTimeOffset OccurredAt);

public sealed record FinancePaymentRunExecuted(Guid TenantId, Guid ProposalId,
    Guid PayableId, decimal GrossAmount, decimal TdsAmount, decimal NetAmount,
    DateTimeOffset OccurredAt);

public sealed record FinancePostingFailed(Guid TenantId, Guid PostingFailureId,
    string SourceType, Guid SourceId, string Reason, DateTimeOffset OccurredAt);

public sealed record GstReturnGenerated(Guid TenantId, Guid GstFilingId,
    string ReturnType, string Period, decimal OutputTax, decimal Itc,
    decimal NetPayable, DateTimeOffset OccurredAt);

public sealed record GstCreditNoteIssued(Guid TenantId, Guid CreditNoteId,
    Guid ReturnId, decimal TaxableValue, decimal Cgst, decimal Sgst,
    decimal Igst, string Period, DateTimeOffset OccurredAt);

public sealed record ItcMismatchFound(Guid TenantId, Guid MismatchCaseId,
    Guid? ItcClaimId, string SupplierGstin, string InvoiceNumber,
    decimal DifferenceAmount, string Reason, DateTimeOffset OccurredAt);

public sealed record GstRegistrationCreated(Guid TenantId, Guid RegistrationId,
    string Gstin, string StateCode, string Scheme, DateTimeOffset OccurredAt);

// ---------------------------------------------------------------------------
// Slice 13 deterministic engines (E14/E16). No AI model events: detection
// is rules, execution is human-approved, future home-grown C# SLM agents
// submit proposals through the Exceptions API as callers.
// ---------------------------------------------------------------------------

public sealed record ForecastRunCompleted(Guid TenantId, Guid RunId, Guid SkuId,
    Guid StoreId, string Method, int Horizon, DateTimeOffset OccurredAt);

public sealed record RecommendationExecutionInstructed(Guid TenantId, Guid ExecutionId,
    string RecommendationType, Guid EntityId, string ImageJson, DateTimeOffset OccurredAt);

public sealed record RecommendationRollbackInstructed(Guid TenantId, Guid ExecutionId,
    string RecommendationType, Guid EntityId, string ImageJson, DateTimeOffset OccurredAt);

public sealed record SubcontractStockLegInstructed(Guid TenantId, Guid SubcontractOrderId,
    string LegKind, Guid SkuId, Guid StoreId, decimal Qty, string? ChallanNumber,
    DateTimeOffset OccurredAt);

public sealed record ProductionCostVarianceComputed(Guid TenantId, Guid WorkOrderId,
    decimal StandardTotal, decimal ActualTotal, decimal Variance, decimal UnitCostActual,
    decimal QtyProduced, DateTimeOffset OccurredAt);

public sealed record ProductionActualRecorded(Guid TenantId, Guid WorkOrderId, Guid FgSkuId,
    string Period, decimal QtyProduced, decimal QtyScrapped, DateTimeOffset OccurredAt);

public sealed record ReportDeliveryIntentRecorded(Guid TenantId, Guid ScheduleId,
    string ReportCode, string RecipientRole, string Channel, string IntentStatus,
    DateTimeOffset OccurredAt);

// ---------------------------------------------------------------------------
// Slice 14 integration dispatcher/adapters (E15). External points stay
// placeholders: these events record dispatcher/import outcomes inside
// Anaya; no vendor is named and no live vendor call is implied.
// ---------------------------------------------------------------------------

public sealed record WebhookDeliveryDeadLettered(Guid TenantId, Guid DeliveryId,
    Guid WebhookId, string? EventType, int Attempts, string? LastError,
    DateTimeOffset OccurredAt);

public sealed record ImportRowsCommitted(Guid TenantId, Guid ImportJobId,
    string EntityType, int CommittedRows, int RejectedRows,
    DateTimeOffset OccurredAt);

/// <summary>Slice A import appliers: committed rows with payload.
/// RowsJson = [{"rowNumber":1,"fields":{"code":"..."}}]. The owning
/// service applies (SKU→Catalog, CUSTOMER→Customer,
/// OPENING_STOCK→Inventory) and answers ImportRowsApplied; Integration
/// never writes another service's tables.</summary>
public sealed record ImportRowsApplyRequested(Guid TenantId, Guid ImportJobId,
    string EntityType, string RowsJson, DateTimeOffset OccurredAt);

/// <summary>Per-row outcome. FailuresJson = [{"rowNumber":1,"error":"..."}].</summary>
public sealed record ImportRowsApplied(Guid TenantId, Guid ImportJobId,
    string EntityType, int AppliedRows, int FailedRows, string FailuresJson,
    DateTimeOffset OccurredAt);

public sealed record ExportGenerated(Guid TenantId, Guid ExportJobId,
    string EntityType, string Format, int RowCount, string ContentHash,
    DateTimeOffset OccurredAt);
