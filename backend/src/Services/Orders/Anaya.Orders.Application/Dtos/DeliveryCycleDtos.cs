using Anaya.Orders.Domain;

namespace Anaya.Orders.Application;

// Slice 9 (E7) DTOs. Actor/approver identity is never in a request body —
// handlers take it from JWT claims via IActorProvider.

public sealed record CreateDeliverySlotRequest(Guid? StoreId, DateOnly SlotDate,
    TimeOnly StartTime, TimeOnly EndTime, int Capacity);
public sealed record DeliverySlotResponse(Guid Id, Guid? StoreId, DateOnly SlotDate,
    TimeOnly StartTime, TimeOnly EndTime, int Capacity, int BookedCount, bool IsActive)
{
    public static DeliverySlotResponse From(DeliverySlot e) => new(e.Id, e.StoreId,
        e.SlotDate, e.StartTime, e.EndTime, e.Capacity, e.BookedCount, e.IsActive);
}

public sealed record CreateServiceableAreaRequest(string Pincode, Guid? StoreId, string? AreaName);
public sealed record ServiceableAreaResponse(Guid Id, string Pincode, Guid? StoreId,
    string? AreaName, bool IsActive)
{
    public static ServiceableAreaResponse From(ServiceableArea e) => new(e.Id, e.Pincode,
        e.StoreId, e.AreaName, e.IsActive);
}

public sealed record CreateDeliveryChargeRuleRequest(string Code, decimal FlatCharge,
    decimal? FreeAboveAmount, decimal CodFee, decimal PerKmCharge, decimal SlotSurcharge);
public sealed record DeliveryChargeRuleResponse(Guid Id, string Code, decimal FlatCharge,
    decimal? FreeAboveAmount, decimal CodFee, decimal PerKmCharge, decimal SlotSurcharge,
    bool IsActive)
{
    public static DeliveryChargeRuleResponse From(DeliveryChargeRule e) => new(e.Id, e.Code,
        e.FlatCharge, e.FreeAboveAmount, e.CodFee, e.PerKmCharge, e.SlotSurcharge, e.IsActive);
}

public sealed record SetDeliveryDetailsRequest(string FulfilmentType, string PaymentMode,
    string? SourceType, string? Name, string? Phone, string? Address, string? City,
    string? Pincode, decimal? Latitude, decimal? Longitude, Guid? SlotId,
    Guid? ChargeRuleId, decimal? DistanceKm, bool SlotSurchargeApplies,
    DateOnly? PromiseDate);

public sealed record OrderInvoiceResponse(Guid Id, Guid OrderId, Guid? StoreId,
    string InvoiceNumber, string Status, decimal GoodsTotal, decimal TaxableAmount,
    decimal CgstAmount, decimal SgstAmount, decimal IgstAmount, decimal DeliveryCharge,
    decimal CodFee, decimal GrandTotal, decimal RefundedAmount, string PaymentMode,
    string? PlaceOfSupply, DateTimeOffset IssuedAt)
{
    public static OrderInvoiceResponse From(OrderInvoice e) => new(e.Id, e.OrderId, e.StoreId,
        e.InvoiceNumber, e.Status, e.GoodsTotal, e.TaxableAmount, e.CgstAmount,
        e.SgstAmount, e.IgstAmount, e.DeliveryCharge, e.CodFee, e.GrandTotal,
        e.RefundedAmount, e.PaymentMode, e.PlaceOfSupply, e.IssuedAt);
}

public sealed record OrderInvoiceLineResponse(Guid Id, Guid InvoiceId, Guid OrderLineId,
    Guid SkuId, string? HsnCode, decimal Qty, decimal UnitPrice, decimal TaxRatePercent,
    decimal TaxableAmount, decimal TaxAmount, decimal LineTotal)
{
    public static OrderInvoiceLineResponse From(OrderInvoiceLine e) => new(e.Id, e.InvoiceId,
        e.OrderLineId, e.SkuId, e.HsnCode, e.Qty, e.UnitPrice, e.TaxRatePercent,
        e.TaxableAmount, e.TaxAmount, e.LineTotal);
}

public sealed record CreateDispatchDocumentRequest(string? VehicleNumber, string? DriverName,
    string? DriverPhone, string? RouteCode, string? CarrierCode, string? AwbNumber,
    string? GatePassNumber);
public sealed record DispatchDocumentResponse(Guid Id, Guid FulfilmentId, Guid OrderId,
    string ChallanNumber, string ManifestNumber, string? VehicleNumber, string? DriverName,
    string? RouteCode, string? CarrierCode, string? AwbNumber, string EwayStatus,
    string? GatePassNumber, int? CartonCount, decimal? WeightKg)
{
    public static DispatchDocumentResponse From(DispatchDocument e, Fulfilment? f = null) =>
        new(e.Id, e.FulfilmentId, e.OrderId, e.ChallanNumber, e.ManifestNumber,
            e.VehicleNumber, e.DriverName, e.RouteCode, e.CarrierCode, e.AwbNumber,
            e.EwayStatus, e.GatePassNumber, f?.CartonCount, f?.WeightKg);
}

public sealed record AssignRiderRequest(Guid? RiderId, string RiderName, string? RiderPhone);

public sealed record PodRequest(string? RecipientName, string? Otp, string? SignatureRef,
    string? PhotoRef, decimal? Latitude, decimal? Longitude,
    DateTimeOffset? CapturedAt, string? IdempotencyKey,
    IReadOnlyList<DeliveryLineRequest>? Lines);

public sealed record DeliveryLineRequest(Guid OrderLineId, decimal QtyDelivered,
    decimal QtyRefused, decimal QtyDamaged, string? Note);

public sealed record DeliveryLineResponse(Guid Id, Guid DeliveryId, Guid OrderLineId,
    Guid SkuId, decimal QtyDispatched, decimal QtyDelivered, decimal QtyRefused,
    decimal QtyDamaged, string? Note)
{
    public static DeliveryLineResponse From(DeliveryLine e) => new(e.Id, e.DeliveryId,
        e.OrderLineId, e.SkuId, e.QtyDispatched, e.QtyDelivered, e.QtyRefused,
        e.QtyDamaged, e.Note);
}

public sealed record FailDeliveryRequest(string Reason, DateTimeOffset? NextAttemptAt);
public sealed record RtoRequest(string Reason);

public sealed record CodCollectionResponse(Guid Id, Guid DeliveryId, Guid OrderId,
    decimal AmountDue, decimal AmountCollected, string Status, string? Method,
    string? Reference, DateTimeOffset? CollectedAt)
{
    public static CodCollectionResponse From(CodCollection e) => new(e.Id, e.DeliveryId,
        e.OrderId, e.AmountDue, e.AmountCollected, e.Status, e.Method, e.Reference,
        e.CollectedAt);
}
public sealed record RecordCodCollectionRequest(decimal Amount, string Method, string? Reference);

public sealed record CreateCourierSettlementRequest(string Courier, string RemittanceReference,
    decimal RemittedAmount, decimal CourierChargePayable,
    IReadOnlyList<Guid> CodCollectionIds);
public sealed record CourierSettlementResponse(Guid Id, string Courier,
    string RemittanceReference, decimal ExpectedAmount, decimal RemittedAmount,
    decimal ShortageAmount, decimal CourierChargePayable, string Status)
{
    public static CourierSettlementResponse From(CourierSettlement e) => new(e.Id, e.Courier,
        e.RemittanceReference, e.ExpectedAmount, e.RemittedAmount, e.ShortageAmount,
        e.CourierChargePayable, e.Status);
}

public sealed record CreatePickupRequestRequest(Guid OrderId, Guid? ReturnId, Guid? DeliveryId,
    string PickupType, Guid? SlotId, string? Address, string? Phone, string? Courier);
public sealed record PickupRequestResponse(Guid Id, Guid OrderId, Guid? ReturnId,
    Guid? DeliveryId, string PickupType, string Status, Guid? SlotId, string? Courier,
    string? FailureReason, DateTimeOffset? PickedUpAt)
{
    public static PickupRequestResponse From(PickupRequest e) => new(e.Id, e.OrderId,
        e.ReturnId, e.DeliveryId, e.PickupType, e.Status, e.SlotId, e.Courier,
        e.FailureReason, e.PickedUpAt);
}

public sealed record AllocatePartialRequest(IReadOnlyList<AllocateLineRequest> Lines,
    DateOnly? PromiseDate);
public sealed record AllocateLineRequest(Guid OrderLineId, decimal Qty);
public sealed record SubstituteLineRequest(Guid SubstituteSkuId, decimal Qty, string? Reason);
public sealed record CancelAfterPickRequest(string Reason);

public sealed record ChannelImportRequest(Guid ChannelId, string ExternalOrderId,
    string PayloadJson, bool MappingRequired, string OrderNumber, Guid? StoreId,
    string IdempotencyKey, IReadOnlyList<AddOrderLineRequest>? Lines);
public sealed record ChannelOrderImportResponse(Guid Id, Guid ChannelId, string ExternalOrderId,
    string Status, Guid? OrderId, string? MappingNote)
{
    public static ChannelOrderImportResponse From(ChannelOrderImport e) => new(e.Id,
        e.ChannelId, e.ExternalOrderId, e.Status, e.OrderId, e.MappingNote);
}

public sealed record OrderTrackingResponse(Guid OrderId, string OrderNumber, string Status,
    string FulfilmentType, DateOnly? PromiseDate, string? SlotLabel, string? Courier,
    string? TrackingNumber, string? RiderName, int AttemptCount,
    DateTimeOffset? DeliveredAt, string? InvoiceNumber);

public sealed record NotificationLogResponse(Guid Id, Guid OrderId, string Channel,
    string TemplateCode, string Recipient, string Status, DateTimeOffset CreatedAt)
{
    public static NotificationLogResponse From(NotificationLog e) => new(e.Id, e.OrderId,
        e.Channel, e.TemplateCode, e.Recipient, e.Status, e.CreatedAt);
}

public sealed record RecordPackRequest(int CartonCount, decimal? WeightKg,
    string? Dimensions, string? Note);
public sealed record RecordPickRequest(IReadOnlyList<PickLineRequest> Lines);
public sealed record PickLineRequest(Guid FulfilmentLineId, decimal QtyPicked, string? ShortReason);
