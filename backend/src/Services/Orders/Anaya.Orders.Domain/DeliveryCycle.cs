using Anaya.Shared.Kernel;

namespace Anaya.Orders.Domain;

// Slice 9 — billing + delivery + POD + settlement (E7). All entities are
// tenant-scoped IAuditable rows in the orders schema; cross-service
// references (store, SKU, return, rider user) are plain uuids, no FKs.
// External parties (courier, notification provider, payment gateway) are
// configuration labels / placeholder seams only — no vendor is invented
// and no live call is made from this service.

/// <summary>Delivery slot with capacity (S-E7.1). BookedCount is derived by booking, never typed.</summary>
public sealed class DeliverySlot : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid? StoreId { get; private set; }
    public DateOnly SlotDate { get; private set; }
    public TimeOnly StartTime { get; private set; }
    public TimeOnly EndTime { get; private set; }
    public int Capacity { get; private set; }
    public int BookedCount { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private DeliverySlot() { }

    public static Result<DeliverySlot> Create(Guid? storeId, DateOnly slotDate,
        TimeOnly start, TimeOnly end, int capacity)
    {
        if (slotDate == default)
            return Result<DeliverySlot>.Failure(Errors.Validation("SlotDate is required."));
        if (end <= start)
            return Result<DeliverySlot>.Failure(Errors.Validation("Slot end must be after start."));
        if (capacity <= 0)
            return Result<DeliverySlot>.Failure(Errors.Validation("Slot capacity must be greater than zero."));
        return Result<DeliverySlot>.Success(new DeliverySlot
        {
            Id = Guid.NewGuid(), StoreId = storeId, SlotDate = slotDate,
            StartTime = start, EndTime = end, Capacity = capacity,
        });
    }

    public Result Book()
    {
        if (!IsActive)
            return Result.Failure(Errors.Validation("Delivery slot is not active."));
        if (BookedCount >= Capacity)
            return Result.Failure(Errors.Validation("Delivery slot is full."));
        BookedCount++;
        return Result.Success();
    }

    public void Release()
    {
        if (BookedCount > 0) BookedCount--;
    }

    public void Deactivate() => IsActive = false;
}

/// <summary>Serviceable pincode for home delivery, optionally per store (S-E7.1).</summary>
public sealed class ServiceableArea : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Pincode { get; private set; } = string.Empty;
    public Guid? StoreId { get; private set; }
    public string? AreaName { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private ServiceableArea() { }

    public static Result<ServiceableArea> Create(string pincode, Guid? storeId, string? areaName)
    {
        if (string.IsNullOrWhiteSpace(pincode) || pincode.Trim().Length is < 4 or > 10)
            return Result<ServiceableArea>.Failure(Errors.Validation("A valid pincode is required."));
        return Result<ServiceableArea>.Success(new ServiceableArea
        {
            Id = Guid.NewGuid(), Pincode = pincode.Trim(), StoreId = storeId,
            AreaName = string.IsNullOrWhiteSpace(areaName) ? null : areaName.Trim(),
        });
    }

    public void Deactivate() => IsActive = false;
}

/// <summary>
/// Delivery charge rule (S-E7.10): flat charge, free-above threshold,
/// COD fee, optional per-km and slot surcharge. Charge is computed from
/// the rule in the handler — derived, never typed on the order.
/// </summary>
public sealed class DeliveryChargeRule : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public decimal FlatCharge { get; private set; }
    public decimal? FreeAboveAmount { get; private set; }
    public decimal CodFee { get; private set; }
    public decimal PerKmCharge { get; private set; }
    public decimal SlotSurcharge { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private DeliveryChargeRule() { }

    public static Result<DeliveryChargeRule> Create(string code, decimal flatCharge,
        decimal? freeAboveAmount, decimal codFee, decimal perKmCharge, decimal slotSurcharge)
    {
        if (string.IsNullOrWhiteSpace(code))
            return Result<DeliveryChargeRule>.Failure(Errors.Validation("Charge rule code is required."));
        if (flatCharge < 0 || codFee < 0 || perKmCharge < 0 || slotSurcharge < 0
            || freeAboveAmount is < 0)
            return Result<DeliveryChargeRule>.Failure(Errors.Validation("Charge amounts cannot be negative."));
        return Result<DeliveryChargeRule>.Success(new DeliveryChargeRule
        {
            Id = Guid.NewGuid(), Code = code.Trim(), FlatCharge = flatCharge,
            FreeAboveAmount = freeAboveAmount, CodFee = codFee,
            PerKmCharge = perKmCharge, SlotSurcharge = slotSurcharge,
        });
    }

    /// <summary>Derived charge for a goods total / distance / payment mode.</summary>
    public (decimal DeliveryCharge, decimal CodFee) Quote(decimal goodsTotal,
        decimal? distanceKm, bool isCod, bool slotSurchargeApplies)
    {
        var charge = FreeAboveAmount.HasValue && goodsTotal >= FreeAboveAmount.Value
            ? 0m
            : FlatCharge + PerKmCharge * (distanceKm ?? 0m)
                + (slotSurchargeApplies ? SlotSurcharge : 0m);
        return (decimal.Round(charge, 2), isCod ? CodFee : 0m);
    }

    public void Deactivate() => IsActive = false;
}

/// <summary>
/// Order tax invoice (S-E7.2): server serial per store+FY (same shape as
/// POS Slice 6), GST breakup derived from line tax snapshots. Tax-inclusive
/// unit prices are back-calculated (adopted POS default); CGST/SGST vs
/// IGST by place-of-supply flag supplied from config at issue time.
/// </summary>
public sealed class OrderInvoice : IAuditable
{
    public const string Issued = "ISSUED";
    public const string Cancelled = "CANCELLED";
    public const string PartiallyRefunded = "PARTIALLY_REFUNDED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid OrderId { get; private set; }
    public Guid? StoreId { get; private set; }
    public string InvoiceNumber { get; private set; } = string.Empty;
    public string Series { get; private set; } = string.Empty;
    public long Serial { get; private set; }
    public string Status { get; private set; } = Issued;
    public decimal GoodsTotal { get; private set; }
    public decimal TaxableAmount { get; private set; }
    public decimal CgstAmount { get; private set; }
    public decimal SgstAmount { get; private set; }
    public decimal IgstAmount { get; private set; }
    public decimal DeliveryCharge { get; private set; }
    public decimal CodFee { get; private set; }
    public decimal GrandTotal { get; private set; }
    public decimal RefundedAmount { get; private set; }
    public string PaymentMode { get; private set; } = Order.Prepaid;
    public string? PlaceOfSupply { get; private set; }
    public DateTimeOffset IssuedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private OrderInvoice() { }

    public static OrderInvoice Issue(Guid orderId, Guid? storeId, string series, long serial,
        decimal goodsTotal, decimal taxable, decimal cgst, decimal sgst, decimal igst,
        decimal deliveryCharge, decimal codFee, string paymentMode, string? placeOfSupply)
        => new()
        {
            Id = Guid.NewGuid(), OrderId = orderId, StoreId = storeId,
            Series = series, Serial = serial,
            InvoiceNumber = $"{series}/{serial:D6}",
            GoodsTotal = goodsTotal, TaxableAmount = taxable,
            CgstAmount = cgst, SgstAmount = sgst, IgstAmount = igst,
            DeliveryCharge = deliveryCharge, CodFee = codFee,
            GrandTotal = goodsTotal + deliveryCharge + codFee,
            PaymentMode = paymentMode, PlaceOfSupply = placeOfSupply,
            IssuedAt = DateTimeOffset.UtcNow,
        };

    /// <summary>Pro-rata refund on partial refusal/return (S-E7.5/S-E7.10), capped at grand total.</summary>
    public Result RecordRefund(decimal amount)
    {
        if (amount <= 0)
            return Result.Failure(Errors.Validation("Refund amount must be greater than zero."));
        if (RefundedAmount + amount > GrandTotal)
            return Result.Failure(Errors.Validation(
                $"Refund {amount} exceeds the unrefunded invoice balance {GrandTotal - RefundedAmount}."));
        RefundedAmount += amount;
        Status = PartiallyRefunded;
        return Result.Success();
    }
}

public sealed class OrderInvoiceLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid InvoiceId { get; private set; }
    public Guid OrderLineId { get; private set; }
    public Guid SkuId { get; private set; }
    public string? HsnCode { get; private set; }
    public decimal Qty { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal TaxRatePercent { get; private set; }
    public decimal TaxableAmount { get; private set; }
    public decimal TaxAmount { get; private set; }
    public decimal LineTotal { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private OrderInvoiceLine() { }

    public static OrderInvoiceLine Create(Guid invoiceId, Guid orderLineId, Guid skuId,
        string? hsnCode, decimal qty, decimal unitPrice, decimal taxRatePercent)
    {
        var lineTotal = decimal.Round(qty * unitPrice, 2);
        // Slice 11 (S-E9.6): single shared TaxEngine, tax-inclusive adopted
        // default — same computation as POS and Catalog preview.
        var tax = TaxEngine.Compute(new TaxInput(lineTotal, taxRatePercent));
        var taxable = tax.IsSuccess ? tax.Value!.TaxableValue : lineTotal;
        return new OrderInvoiceLine
        {
            Id = Guid.NewGuid(), InvoiceId = invoiceId, OrderLineId = orderLineId,
            SkuId = skuId, HsnCode = hsnCode, Qty = qty, UnitPrice = unitPrice,
            TaxRatePercent = taxRatePercent, TaxableAmount = taxable,
            TaxAmount = lineTotal - taxable, LineTotal = lineTotal,
        };
    }
}

/// <summary>
/// Dispatch documentation (S-E7.7): challan + manifest + vehicle/driver/
/// route. AWB / e-way are placeholder fields — filled only when a carrier
/// is configured (Integration, Slice 14); never invented here.
/// </summary>
public sealed class DispatchDocument : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid FulfilmentId { get; private set; }
    public Guid OrderId { get; private set; }
    public string ChallanNumber { get; private set; } = string.Empty;
    public string ManifestNumber { get; private set; } = string.Empty;
    public string? VehicleNumber { get; private set; }
    public string? DriverName { get; private set; }
    public string? DriverPhone { get; private set; }
    public string? RouteCode { get; private set; }
    public string? CarrierCode { get; private set; }
    public string? AwbNumber { get; private set; }
    public string EwayStatus { get; private set; } = "NOT_CONFIGURED";
    public string? GatePassNumber { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private DispatchDocument() { }

    public static Result<DispatchDocument> Create(Guid fulfilmentId, Guid orderId,
        string challanNumber, string manifestNumber, string? vehicleNumber,
        string? driverName, string? driverPhone, string? routeCode,
        string? carrierCode, string? awbNumber, string? gatePassNumber)
    {
        if (fulfilmentId == Guid.Empty || orderId == Guid.Empty)
            return Result<DispatchDocument>.Failure(Errors.Validation("FulfilmentId and OrderId are required."));
        if (string.IsNullOrWhiteSpace(challanNumber) || string.IsNullOrWhiteSpace(manifestNumber))
            return Result<DispatchDocument>.Failure(Errors.Validation("Challan and manifest numbers are required."));
        return Result<DispatchDocument>.Success(new DispatchDocument
        {
            Id = Guid.NewGuid(), FulfilmentId = fulfilmentId, OrderId = orderId,
            ChallanNumber = challanNumber.Trim(), ManifestNumber = manifestNumber.Trim(),
            VehicleNumber = vehicleNumber?.Trim(), DriverName = driverName?.Trim(),
            DriverPhone = driverPhone?.Trim(), RouteCode = routeCode?.Trim(),
            CarrierCode = carrierCode?.Trim(), AwbNumber = awbNumber?.Trim(),
            GatePassNumber = gatePassNumber?.Trim(),
            EwayStatus = "NOT_CONFIGURED",
        });
    }
}

/// <summary>Per-line delivery outcome (S-E7.5): delivered / refused / damaged.</summary>
public sealed class DeliveryLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid DeliveryId { get; private set; }
    public Guid OrderLineId { get; private set; }
    public Guid SkuId { get; private set; }
    public decimal QtyDispatched { get; private set; }
    public decimal QtyDelivered { get; private set; }
    public decimal QtyRefused { get; private set; }
    public decimal QtyDamaged { get; private set; }
    public string? Note { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private DeliveryLine() { }

    public static Result<DeliveryLine> Create(Guid deliveryId, Guid orderLineId, Guid skuId,
        decimal qtyDispatched, decimal qtyDelivered, decimal qtyRefused, decimal qtyDamaged,
        string? note)
    {
        if (qtyDispatched <= 0 || qtyDelivered < 0 || qtyRefused < 0 || qtyDamaged < 0)
            return Result<DeliveryLine>.Failure(Errors.Validation("Delivery line quantities are invalid."));
        if (qtyDelivered + qtyRefused + qtyDamaged > qtyDispatched)
            return Result<DeliveryLine>.Failure(Errors.Validation(
                "Delivered + refused + damaged cannot exceed dispatched qty."));
        return Result<DeliveryLine>.Success(new DeliveryLine
        {
            Id = Guid.NewGuid(), DeliveryId = deliveryId, OrderLineId = orderLineId,
            SkuId = skuId, QtyDispatched = qtyDispatched, QtyDelivered = qtyDelivered,
            QtyRefused = qtyRefused, QtyDamaged = qtyDamaged, Note = note?.Trim(),
        });
    }
}

/// <summary>COD collection record per delivery (S-E7.12).</summary>
public sealed class CodCollection : IAuditable
{
    public const string Due = "DUE";
    public const string Collected = "COLLECTED";
    public const string Short = "SHORT";
    public const string Settled = "SETTLED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid DeliveryId { get; private set; }
    public Guid OrderId { get; private set; }
    public decimal AmountDue { get; private set; }
    public decimal AmountCollected { get; private set; }
    public string Status { get; private set; } = Due;
    public string? Method { get; private set; }
    public string? Reference { get; private set; }
    public Guid? CollectedBy { get; set; }
    public DateTimeOffset? CollectedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private CodCollection() { }

    public static Result<CodCollection> Create(Guid deliveryId, Guid orderId, decimal amountDue)
    {
        if (amountDue < 0)
            return Result<CodCollection>.Failure(Errors.Validation("COD amount due cannot be negative."));
        return Result<CodCollection>.Success(new CodCollection
        {
            Id = Guid.NewGuid(), DeliveryId = deliveryId, OrderId = orderId, AmountDue = amountDue,
        });
    }

    public Result RecordCollection(decimal amount, string method, string? reference, Guid? actorId)
    {
        if (Status is Collected or Settled)
            return Result.Failure(Errors.Validation($"COD is already {Status}."));
        if (amount < 0)
            return Result.Failure(Errors.Validation("Collected amount cannot be negative."));
        if (string.IsNullOrWhiteSpace(method))
            return Result.Failure(Errors.Validation("Collection method is required."));
        AmountCollected = amount;
        Method = method.Trim();
        Reference = reference?.Trim();
        CollectedBy = actorId;
        CollectedAt = DateTimeOffset.UtcNow;
        Status = amount >= AmountDue ? Collected : Short;
        return Result.Success();
    }

    public Result MarkSettled()
    {
        if (Status is not (Collected or Short))
            return Result.Failure(Errors.Validation(
                $"Only a COLLECTED or SHORT COD record can settle (current status: {Status})."));
        Status = Settled;
        return Result.Success();
    }
}

/// <summary>
/// Courier/COD remittance settlement (S-E7.12): expected vs remitted,
/// shortage cased, courier charge payable recorded. Maker-checker:
/// approver (JWT) must differ from creator (JWT).
/// </summary>
public sealed class CourierSettlement : IAuditable
{
    public const string Draft = "DRAFT";
    public const string Matched = "MATCHED";
    public const string Shortage = "SHORTAGE";
    public const string Approved = "APPROVED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Courier { get; private set; } = string.Empty;
    public string RemittanceReference { get; private set; } = string.Empty;
    public decimal ExpectedAmount { get; private set; }
    public decimal RemittedAmount { get; private set; }
    public decimal ShortageAmount => ExpectedAmount - RemittedAmount;
    public decimal CourierChargePayable { get; private set; }
    public string Status { get; private set; } = Draft;
    public Guid? ApprovedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private CourierSettlement() { }

    public static Result<CourierSettlement> Create(string courier, string remittanceReference,
        decimal expectedAmount, decimal remittedAmount, decimal courierChargePayable, Guid? createdBy)
    {
        if (string.IsNullOrWhiteSpace(courier) || string.IsNullOrWhiteSpace(remittanceReference))
            return Result<CourierSettlement>.Failure(Errors.Validation("Courier and remittance reference are required."));
        if (expectedAmount < 0 || remittedAmount < 0 || courierChargePayable < 0)
            return Result<CourierSettlement>.Failure(Errors.Validation("Settlement amounts cannot be negative."));
        return Result<CourierSettlement>.Success(new CourierSettlement
        {
            Id = Guid.NewGuid(), Courier = courier.Trim(),
            RemittanceReference = remittanceReference.Trim(),
            ExpectedAmount = expectedAmount, RemittedAmount = remittedAmount,
            CourierChargePayable = courierChargePayable, CreatedBy = createdBy,
            Status = remittedAmount >= expectedAmount ? Matched : Shortage,
        });
    }

    public Result Approve(Guid approverId)
    {
        if (Status == Approved)
            return Result.Failure(Errors.Validation("Settlement is already approved."));
        if (CreatedBy.HasValue && CreatedBy.Value == approverId)
            return Result.Failure(Errors.Validation(
                "Maker-checker: the settlement creator cannot approve their own settlement."));
        Status = Approved;
        ApprovedBy = approverId;
        return Result.Success();
    }
}

public sealed class CourierSettlementLine : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid SettlementId { get; private set; }
    public Guid CodCollectionId { get; private set; }
    public decimal Amount { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private CourierSettlementLine() { }

    public static CourierSettlementLine Create(Guid settlementId, Guid codCollectionId, decimal amount)
        => new()
        {
            Id = Guid.NewGuid(), SettlementId = settlementId,
            CodCollectionId = codCollectionId, Amount = amount,
        };
}

/// <summary>
/// Returns pickup / exchange deliver-and-collect visit (S-E7.8). The return
/// document itself stays in Returns; this schedules and receipts the visit.
/// </summary>
public sealed class PickupRequest : IAuditable
{
    public const string Scheduled = "SCHEDULED";
    public const string PickedUp = "PICKED_UP";
    public const string Failed = "FAILED";
    public const string Cancelled = "CANCELLED";
    public const string TypeReturn = "RETURN";
    public const string TypeExchange = "EXCHANGE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid OrderId { get; private set; }
    public Guid? ReturnId { get; private set; }
    public Guid? DeliveryId { get; private set; }
    public string PickupType { get; private set; } = TypeReturn;
    public string Status { get; private set; } = Scheduled;
    public Guid? SlotId { get; private set; }
    public string? Address { get; private set; }
    public string? Phone { get; private set; }
    public string? Courier { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset? PickedUpAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private PickupRequest() { }

    public static Result<PickupRequest> Create(Guid orderId, Guid? returnId, Guid? deliveryId,
        string pickupType, Guid? slotId, string? address, string? phone, string? courier)
    {
        if (orderId == Guid.Empty)
            return Result<PickupRequest>.Failure(Errors.Validation("OrderId is required."));
        if (pickupType is not (TypeReturn or TypeExchange))
            return Result<PickupRequest>.Failure(Errors.Validation($"Unknown pickup type '{pickupType}'."));
        if (pickupType == TypeExchange && deliveryId is null)
            return Result<PickupRequest>.Failure(Errors.Validation(
                "An exchange visit must link the delivery that brings the replacement."));
        return Result<PickupRequest>.Success(new PickupRequest
        {
            Id = Guid.NewGuid(), OrderId = orderId, ReturnId = returnId,
            DeliveryId = deliveryId, PickupType = pickupType, SlotId = slotId,
            Address = address?.Trim(), Phone = phone?.Trim(), Courier = courier?.Trim(),
        });
    }

    public Result MarkPickedUp()
    {
        if (Status != Scheduled)
            return Result.Failure(Errors.Validation(
                $"Only a SCHEDULED pickup can be picked up (current status: {Status})."));
        Status = PickedUp;
        PickedUpAt = DateTimeOffset.UtcNow;
        return Result.Success();
    }

    public Result MarkFailed(string reason)
    {
        if (Status != Scheduled)
            return Result.Failure(Errors.Validation(
                $"Only a SCHEDULED pickup can fail (current status: {Status})."));
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure(Errors.Validation("A pickup failure reason is required."));
        Status = Failed;
        FailureReason = reason.Trim();
        return Result.Success();
    }
}

/// <summary>
/// Customer notification placeholder log (S-E7.11): status-change intents
/// recorded config-gated; sending is an interface seam, no vendor invented.
/// </summary>
public sealed class NotificationLog : IAuditable
{
    public const string Queued = "QUEUED";
    public const string SkippedNotConfigured = "SKIPPED_NOT_CONFIGURED";
    public const string Sent = "SENT";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid OrderId { get; private set; }
    public string Channel { get; private set; } = string.Empty;
    public string TemplateCode { get; private set; } = string.Empty;
    public string Recipient { get; private set; } = string.Empty;
    public string Status { get; private set; } = Queued;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private NotificationLog() { }

    public static NotificationLog Create(Guid orderId, string channel, string templateCode,
        string recipient, bool providerConfigured)
        => new()
        {
            Id = Guid.NewGuid(), OrderId = orderId, Channel = channel,
            TemplateCode = templateCode, Recipient = recipient,
            Status = providerConfigured ? Queued : SkippedNotConfigured,
        };
}

/// <summary>
/// Channel/B2B order ingestion staging (S-E7.13): marketplace/OMS payload
/// lands here with a mapping-queue status; import creates the draft order
/// idempotently. The external contract is a placeholder — no marketplace
/// vendor is invented.
/// </summary>
public sealed class ChannelOrderImport : IAuditable
{
    public const string Received = "RECEIVED";
    public const string MappingRequired = "MAPPING_REQUIRED";
    public const string Imported = "IMPORTED";
    public const string Rejected = "REJECTED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid ChannelId { get; private set; }
    public string ExternalOrderId { get; private set; } = string.Empty;
    public string Status { get; private set; } = Received;
    public Guid? OrderId { get; private set; }
    public string? MappingNote { get; private set; }
    public string PayloadJson { get; private set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private ChannelOrderImport() { }

    public static Result<ChannelOrderImport> Create(Guid channelId, string externalOrderId,
        string payloadJson, bool mappingRequired)
    {
        if (channelId == Guid.Empty || string.IsNullOrWhiteSpace(externalOrderId))
            return Result<ChannelOrderImport>.Failure(Errors.Validation(
                "ChannelId and ExternalOrderId are required."));
        return Result<ChannelOrderImport>.Success(new ChannelOrderImport
        {
            Id = Guid.NewGuid(), ChannelId = channelId,
            ExternalOrderId = externalOrderId.Trim(),
            PayloadJson = string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson,
            Status = mappingRequired ? MappingRequired : Received,
        });
    }

    public Result MarkImported(Guid orderId)
    {
        if (Status == Imported)
            return Result.Failure(Errors.Validation("Channel order is already imported."));
        Status = Imported;
        OrderId = orderId;
        return Result.Success();
    }

    public Result MarkMappingRequired(string note)
    {
        Status = MappingRequired;
        MappingNote = note?.Trim();
        return Result.Success();
    }
}

/// <summary>Substitution agreed for a backordered line (S-E7.9).</summary>
public sealed class OrderLineSubstitution : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid OrderLineId { get; private set; }
    public Guid SubstituteSkuId { get; private set; }
    public decimal Qty { get; private set; }
    public string? Reason { get; private set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    private OrderLineSubstitution() { }

    public static Result<OrderLineSubstitution> Create(Guid orderLineId, Guid substituteSkuId,
        decimal qty, string? reason, Guid? approvedBy)
    {
        if (orderLineId == Guid.Empty || substituteSkuId == Guid.Empty || qty <= 0)
            return Result<OrderLineSubstitution>.Failure(Errors.Validation(
                "OrderLineId, SubstituteSkuId and a positive qty are required."));
        return Result<OrderLineSubstitution>.Success(new OrderLineSubstitution
        {
            Id = Guid.NewGuid(), OrderLineId = orderLineId,
            SubstituteSkuId = substituteSkuId, Qty = qty,
            Reason = reason?.Trim(), ApprovedBy = approvedBy,
        });
    }
}
