using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.DeliveryCycle;

// Slice 9 reads (S-E7.11 tracking + operational lists). Server-side
// pagination with visible totals — no silent caps.

public sealed record ListDeliverySlotsQuery(PaginationParams Paging, Guid? StoreId)
    : IQuery<PagedResult<DeliverySlotResponse>>;
public sealed class ListDeliverySlotsQueryHandler
    : IRequestHandler<ListDeliverySlotsQuery, Result<PagedResult<DeliverySlotResponse>>>
{
    private readonly IDeliverySlotRepository _slots;
    public ListDeliverySlotsQueryHandler(IDeliverySlotRepository slots) => _slots = slots;
    public async Task<Result<PagedResult<DeliverySlotResponse>>> Handle(
        ListDeliverySlotsQuery q, CancellationToken ct)
    {
        var page = await _slots.ListAsync(
            q.StoreId.HasValue ? s => s.StoreId == q.StoreId : null, q.Paging, ct);
        return Result<PagedResult<DeliverySlotResponse>>.Success(new PagedResult<DeliverySlotResponse>(
            page.Items.Select(DeliverySlotResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public sealed record ListServiceableAreasQuery(PaginationParams Paging)
    : IQuery<PagedResult<ServiceableAreaResponse>>;
public sealed class ListServiceableAreasQueryHandler
    : IRequestHandler<ListServiceableAreasQuery, Result<PagedResult<ServiceableAreaResponse>>>
{
    private readonly IServiceableAreaRepository _areas;
    public ListServiceableAreasQueryHandler(IServiceableAreaRepository areas) => _areas = areas;
    public async Task<Result<PagedResult<ServiceableAreaResponse>>> Handle(
        ListServiceableAreasQuery q, CancellationToken ct)
    {
        var page = await _areas.ListAsync(null, q.Paging, ct);
        return Result<PagedResult<ServiceableAreaResponse>>.Success(new PagedResult<ServiceableAreaResponse>(
            page.Items.Select(ServiceableAreaResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public sealed record ListDeliveryChargeRulesQuery(PaginationParams Paging)
    : IQuery<PagedResult<DeliveryChargeRuleResponse>>;
public sealed class ListDeliveryChargeRulesQueryHandler
    : IRequestHandler<ListDeliveryChargeRulesQuery, Result<PagedResult<DeliveryChargeRuleResponse>>>
{
    private readonly IDeliveryChargeRuleRepository _rules;
    public ListDeliveryChargeRulesQueryHandler(IDeliveryChargeRuleRepository rules) => _rules = rules;
    public async Task<Result<PagedResult<DeliveryChargeRuleResponse>>> Handle(
        ListDeliveryChargeRulesQuery q, CancellationToken ct)
    {
        var page = await _rules.ListAsync(null, q.Paging, ct);
        return Result<PagedResult<DeliveryChargeRuleResponse>>.Success(new PagedResult<DeliveryChargeRuleResponse>(
            page.Items.Select(DeliveryChargeRuleResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public sealed record GetOrderInvoiceQuery(Guid OrderId) : IQuery<OrderInvoiceResponse>;
public sealed class GetOrderInvoiceQueryValidator : AbstractValidator<GetOrderInvoiceQuery>
{
    public GetOrderInvoiceQueryValidator() => RuleFor(x => x.OrderId).NotEmpty();
}
public sealed class GetOrderInvoiceQueryHandler
    : IRequestHandler<GetOrderInvoiceQuery, Result<OrderInvoiceResponse>>
{
    private readonly IOrderInvoiceRepository _invoices;
    public GetOrderInvoiceQueryHandler(IOrderInvoiceRepository invoices) => _invoices = invoices;
    public async Task<Result<OrderInvoiceResponse>> Handle(GetOrderInvoiceQuery q, CancellationToken ct)
    {
        var page = await _invoices.ListAsync(i => i.OrderId == q.OrderId,
            new PaginationParams(1, 1), ct);
        return page.Items.Count == 0
            ? Result<OrderInvoiceResponse>.Failure(Errors.NotFound("OrderInvoice"))
            : Result<OrderInvoiceResponse>.Success(OrderInvoiceResponse.From(page.Items[0]));
    }
}

public sealed record ListOrderInvoiceLinesQuery(Guid InvoiceId)
    : IQuery<IReadOnlyList<OrderInvoiceLineResponse>>;
public sealed class ListOrderInvoiceLinesQueryHandler
    : IRequestHandler<ListOrderInvoiceLinesQuery, Result<IReadOnlyList<OrderInvoiceLineResponse>>>
{
    private readonly IOrderInvoiceLineRepository _lines;
    public ListOrderInvoiceLinesQueryHandler(IOrderInvoiceLineRepository lines) => _lines = lines;
    public async Task<Result<IReadOnlyList<OrderInvoiceLineResponse>>> Handle(
        ListOrderInvoiceLinesQuery q, CancellationToken ct)
    {
        var all = new List<OrderInvoiceLineResponse>();
        var page = 1;
        while (true)
        {
            var batch = await _lines.ListAsync(l => l.InvoiceId == q.InvoiceId,
                new PaginationParams(page, 100), ct);
            all.AddRange(batch.Items.Select(OrderInvoiceLineResponse.From));
            if (batch.Items.Count < 100) break;
            page++;
        }
        return Result<IReadOnlyList<OrderInvoiceLineResponse>>.Success(all);
    }
}

public sealed record GetDispatchDocumentQuery(Guid FulfilmentId)
    : IQuery<DispatchDocumentResponse>;
public sealed class GetDispatchDocumentQueryHandler
    : IRequestHandler<GetDispatchDocumentQuery, Result<DispatchDocumentResponse>>
{
    private readonly IDispatchDocumentRepository _documents;
    private readonly IFulfilmentRepository _fulfilments;
    public GetDispatchDocumentQueryHandler(IDispatchDocumentRepository documents,
        IFulfilmentRepository fulfilments)
    { _documents = documents; _fulfilments = fulfilments; }
    public async Task<Result<DispatchDocumentResponse>> Handle(
        GetDispatchDocumentQuery q, CancellationToken ct)
    {
        var page = await _documents.ListAsync(d => d.FulfilmentId == q.FulfilmentId,
            new PaginationParams(1, 1), ct);
        if (page.Items.Count == 0)
            return Result<DispatchDocumentResponse>.Failure(Errors.NotFound("DispatchDocument"));
        var fulfilment = await _fulfilments.GetByIdAsync(q.FulfilmentId, ct);
        return Result<DispatchDocumentResponse>.Success(
            DispatchDocumentResponse.From(page.Items[0], fulfilment));
    }
}

public sealed record ListDeliveryLinesQuery(Guid DeliveryId)
    : IQuery<IReadOnlyList<DeliveryLineResponse>>;
public sealed class ListDeliveryLinesQueryHandler
    : IRequestHandler<ListDeliveryLinesQuery, Result<IReadOnlyList<DeliveryLineResponse>>>
{
    private readonly IDeliveryLineRepository _lines;
    public ListDeliveryLinesQueryHandler(IDeliveryLineRepository lines) => _lines = lines;
    public async Task<Result<IReadOnlyList<DeliveryLineResponse>>> Handle(
        ListDeliveryLinesQuery q, CancellationToken ct)
    {
        var page = await _lines.ListAsync(l => l.DeliveryId == q.DeliveryId,
            new PaginationParams(1, 100), ct);
        return Result<IReadOnlyList<DeliveryLineResponse>>.Success(
            page.Items.Select(DeliveryLineResponse.From).ToList());
    }
}

/// <summary>Customer tracking view (S-E7.11): status, slot/ETA, courier, attempts.</summary>
public sealed record GetOrderTrackingQuery(Guid OrderId) : IQuery<OrderTrackingResponse>;
public sealed class GetOrderTrackingQueryValidator : AbstractValidator<GetOrderTrackingQuery>
{
    public GetOrderTrackingQueryValidator() => RuleFor(x => x.OrderId).NotEmpty();
}
public sealed class GetOrderTrackingQueryHandler
    : IRequestHandler<GetOrderTrackingQuery, Result<OrderTrackingResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IDeliveryRepository _deliveries;
    private readonly IDeliverySlotRepository _slots;
    private readonly IOrderInvoiceRepository _invoices;
    public GetOrderTrackingQueryHandler(IOrderRepository orders,
        IFulfilmentRepository fulfilments, IDeliveryRepository deliveries,
        IDeliverySlotRepository slots, IOrderInvoiceRepository invoices)
    { _orders = orders; _fulfilments = fulfilments; _deliveries = deliveries; _slots = slots; _invoices = invoices; }

    public async Task<Result<OrderTrackingResponse>> Handle(GetOrderTrackingQuery q, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(q.OrderId, ct);
        if (order is null) return Result<OrderTrackingResponse>.Failure(Errors.NotFound("Order"));
        string? slotLabel = null;
        if (order.DeliverySlotId.HasValue)
        {
            var slot = await _slots.GetByIdAsync(order.DeliverySlotId.Value, ct);
            if (slot is not null)
                slotLabel = $"{slot.SlotDate:yyyy-MM-dd} {slot.StartTime:HH:mm}–{slot.EndTime:HH:mm}";
        }
        Domain.Delivery? delivery = null;
        var fulfilments = await _fulfilments.ListAsync(f => f.OrderId == q.OrderId,
            new PaginationParams(1, 100), ct);
        foreach (var fulfilment in fulfilments.Items)
        {
            var deliveries = await _deliveries.ListAsync(d => d.FulfilmentId == fulfilment.Id,
                new PaginationParams(1, 100), ct);
            delivery = deliveries.Items.LastOrDefault() ?? delivery;
        }
        var invoices = await _invoices.ListAsync(i => i.OrderId == q.OrderId,
            new PaginationParams(1, 1), ct);
        return Result<OrderTrackingResponse>.Success(new OrderTrackingResponse(
            order.Id, order.OrderNumber, order.Status, order.FulfilmentType,
            order.PromiseDate, slotLabel, delivery?.Courier, delivery?.TrackingNumber,
            delivery?.RiderName, delivery?.AttemptCount ?? 0, delivery?.DeliveredAt,
            invoices.Items.FirstOrDefault()?.InvoiceNumber));
    }
}

public sealed record ListCodCollectionsQuery(PaginationParams Paging, string? Status)
    : IQuery<PagedResult<CodCollectionResponse>>;
public sealed class ListCodCollectionsQueryHandler
    : IRequestHandler<ListCodCollectionsQuery, Result<PagedResult<CodCollectionResponse>>>
{
    private readonly ICodCollectionRepository _collections;
    public ListCodCollectionsQueryHandler(ICodCollectionRepository collections) => _collections = collections;
    public async Task<Result<PagedResult<CodCollectionResponse>>> Handle(
        ListCodCollectionsQuery q, CancellationToken ct)
    {
        var page = await _collections.ListAsync(
            q.Status is null ? null : c => c.Status == q.Status, q.Paging, ct);
        return Result<PagedResult<CodCollectionResponse>>.Success(new PagedResult<CodCollectionResponse>(
            page.Items.Select(CodCollectionResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public sealed record ListCourierSettlementsQuery(PaginationParams Paging)
    : IQuery<PagedResult<CourierSettlementResponse>>;
public sealed class ListCourierSettlementsQueryHandler
    : IRequestHandler<ListCourierSettlementsQuery, Result<PagedResult<CourierSettlementResponse>>>
{
    private readonly ICourierSettlementRepository _settlements;
    public ListCourierSettlementsQueryHandler(ICourierSettlementRepository settlements)
        => _settlements = settlements;
    public async Task<Result<PagedResult<CourierSettlementResponse>>> Handle(
        ListCourierSettlementsQuery q, CancellationToken ct)
    {
        var page = await _settlements.ListAsync(null, q.Paging, ct);
        return Result<PagedResult<CourierSettlementResponse>>.Success(new PagedResult<CourierSettlementResponse>(
            page.Items.Select(CourierSettlementResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public sealed record ListPickupRequestsQuery(PaginationParams Paging, string? Status)
    : IQuery<PagedResult<PickupRequestResponse>>;
public sealed class ListPickupRequestsQueryHandler
    : IRequestHandler<ListPickupRequestsQuery, Result<PagedResult<PickupRequestResponse>>>
{
    private readonly IPickupRequestRepository _pickups;
    public ListPickupRequestsQueryHandler(IPickupRequestRepository pickups) => _pickups = pickups;
    public async Task<Result<PagedResult<PickupRequestResponse>>> Handle(
        ListPickupRequestsQuery q, CancellationToken ct)
    {
        var page = await _pickups.ListAsync(
            q.Status is null ? null : p => p.Status == q.Status, q.Paging, ct);
        return Result<PagedResult<PickupRequestResponse>>.Success(new PagedResult<PickupRequestResponse>(
            page.Items.Select(PickupRequestResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public sealed record ListNotificationLogsQuery(Guid OrderId)
    : IQuery<IReadOnlyList<NotificationLogResponse>>;
public sealed class ListNotificationLogsQueryHandler
    : IRequestHandler<ListNotificationLogsQuery, Result<IReadOnlyList<NotificationLogResponse>>>
{
    private readonly INotificationLogRepository _logs;
    public ListNotificationLogsQueryHandler(INotificationLogRepository logs) => _logs = logs;
    public async Task<Result<IReadOnlyList<NotificationLogResponse>>> Handle(
        ListNotificationLogsQuery q, CancellationToken ct)
    {
        var page = await _logs.ListAsync(l => l.OrderId == q.OrderId,
            new PaginationParams(1, 100), ct);
        return Result<IReadOnlyList<NotificationLogResponse>>.Success(
            page.Items.Select(NotificationLogResponse.From).ToList());
    }
}

public sealed record ListChannelImportsQuery(PaginationParams Paging, string? Status)
    : IQuery<PagedResult<ChannelOrderImportResponse>>;
public sealed class ListChannelImportsQueryHandler
    : IRequestHandler<ListChannelImportsQuery, Result<PagedResult<ChannelOrderImportResponse>>>
{
    private readonly IChannelOrderImportRepository _imports;
    public ListChannelImportsQueryHandler(IChannelOrderImportRepository imports) => _imports = imports;
    public async Task<Result<PagedResult<ChannelOrderImportResponse>>> Handle(
        ListChannelImportsQuery q, CancellationToken ct)
    {
        var page = await _imports.ListAsync(
            q.Status is null ? null : i => i.Status == q.Status, q.Paging, ct);
        return Result<PagedResult<ChannelOrderImportResponse>>.Success(new PagedResult<ChannelOrderImportResponse>(
            page.Items.Select(ChannelOrderImportResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
