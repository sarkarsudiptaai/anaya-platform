using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using Anaya.Orders.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.DeliveryCycle;

// Slice 9 billing (S-E7.2) + dispatch documentation (S-E7.7) + pack/pick
// unification (S-E7.6).

public static class InvoiceSeries
{
    /// <summary>Indian FY (Apr–Mar) label, e.g. 2026-27 — same rule as POS Slice 6.</summary>
    public static string FinancialYearFor(DateOnly date)
    {
        var start = date.Month >= 4 ? date.Year : date.Year - 1;
        return $"{start}-{(start + 1) % 100:D2}";
    }
}

/// <summary>
/// Issues the order tax invoice at pack/dispatch (policy point, S-E7.2):
/// server serial per store+FY, GST breakup derived from the tax snapshot
/// on each order line — a line with no tax rate fails closed (never
/// silent 0%; explicit 0 = exempt). One invoice per order. Emits
/// OrderInvoiceIssued for Finance/GST. Credit release against the invoice
/// stays Finance (Slice 12); the B2B credit reserve is unchanged here.
/// </summary>
public sealed record GenerateOrderInvoiceCommand(Guid OrderId) : ICommand<OrderInvoiceResponse>;
public sealed class GenerateOrderInvoiceCommandValidator : AbstractValidator<GenerateOrderInvoiceCommand>
{
    public GenerateOrderInvoiceCommandValidator() => RuleFor(x => x.OrderId).NotEmpty();
}
public sealed class GenerateOrderInvoiceCommandHandler
    : IRequestHandler<GenerateOrderInvoiceCommand, Result<OrderInvoiceResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _lines;
    private readonly IOrderInvoiceRepository _invoices;
    private readonly IOrderInvoiceLineRepository _invoiceLines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly DeliveryOptions _options;

    public GenerateOrderInvoiceCommandHandler(IOrderRepository orders, IOrderLineRepository lines,
        IOrderInvoiceRepository invoices, IOrderInvoiceLineRepository invoiceLines,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant,
        DeliveryOptions? options = null)
    {
        _orders = orders; _lines = lines; _invoices = invoices; _invoiceLines = invoiceLines;
        _uow = uow; _outbox = outbox; _tenant = tenant;
        _options = options ?? new DeliveryOptions();
    }

    public async Task<Result<OrderInvoiceResponse>> Handle(GenerateOrderInvoiceCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null) return Result<OrderInvoiceResponse>.Failure(Errors.NotFound("Order"));
        if (order.Status is not (Domain.Order.Packed or Domain.Order.Dispatched
            or Domain.Order.PartiallyDelivered or Domain.Order.Delivered))
            return Result<OrderInvoiceResponse>.Failure(Errors.Validation(
                $"Invoice issues at pack/dispatch; order is {order.Status}."));
        if (await _invoices.ExistsAsync(i => i.OrderId == cmd.OrderId
            && i.Status != Domain.OrderInvoice.Cancelled, ct))
            return Result<OrderInvoiceResponse>.Failure(Errors.Conflict(
                "An invoice already exists for this order."));

        var lines = await Orders.OrderLinesHelper.ListAllAsync(_lines, cmd.OrderId, ct);
        if (lines.Count == 0)
            return Result<OrderInvoiceResponse>.Failure(Errors.Validation("Order has no lines to invoice."));
        var missingTax = lines.FirstOrDefault(l => l.TaxRatePercent is null);
        if (missingTax is not null)
            return Result<OrderInvoiceResponse>.Failure(Errors.Validation(
                $"Order line {missingTax.Id} has no tax rate snapshot; invoicing fails closed rather than billing silent 0% GST."));

        var series = $"ORD-INV/{InvoiceSeries.FinancialYearFor(DateOnly.FromDateTime(DateTime.UtcNow))}";
        long serial = 1;
        var page = 1;
        while (true)
        {
            var batch = await _invoices.ListAsync(i => i.Series == series && i.StoreId == order.StoreId,
                new PaginationParams(page, 100), ct);
            foreach (var existing in batch.Items)
                serial = Math.Max(serial, existing.Serial + 1);
            if (batch.Items.Count < 100) break;
            page++;
        }

        // Build line snapshots first so header totals derive from them.
        var snapshots = lines.Select(l => (Line: l, Snapshot: Domain.OrderInvoiceLine.Create(
            Guid.Empty, l.Id, l.SkuId, l.HsnCode, l.QtyOrdered, l.UnitPrice,
            l.TaxRatePercent!.Value))).ToList();
        var goods = snapshots.Sum(s => s.Snapshot.LineTotal);
        var taxable = snapshots.Sum(s => s.Snapshot.TaxableAmount);
        var tax = snapshots.Sum(s => s.Snapshot.TaxAmount);
        var (cgst, sgst, igst) = _options.InterStateTax
            ? (0m, 0m, tax)
            : (decimal.Round(tax / 2m, 2), tax - decimal.Round(tax / 2m, 2), 0m);

        var invoice = Domain.OrderInvoice.Issue(order.Id, order.StoreId, series, serial,
            goods, taxable, cgst, sgst, igst, order.DeliveryCharge, order.CodFee,
            order.PaymentMode, _options.PlaceOfSupply);
        _invoices.Add(invoice);
        foreach (var (line, _) in snapshots)
        {
            _invoiceLines.Add(Domain.OrderInvoiceLine.Create(invoice.Id, line.Id, line.SkuId,
                line.HsnCode, line.QtyOrdered, line.UnitPrice, line.TaxRatePercent!.Value));
        }

        await _outbox.AddAsync("OrderInvoice", invoice.Id, nameof(OrderInvoiceIssued),
            new OrderInvoiceIssued(_tenant.TenantId, invoice.Id, order.Id,
                invoice.InvoiceNumber, order.StoreId, goods, taxable, cgst, sgst, igst,
                order.DeliveryCharge, order.CodFee, invoice.GrandTotal,
                order.PaymentMode, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<OrderInvoiceResponse>.Success(OrderInvoiceResponse.From(invoice));
    }
}

/// <summary>Records the pack (cartons/weight/dimensions) feeding label + charge (S-E7.6).</summary>
public sealed record RecordPackCommand(Guid FulfilmentId, RecordPackRequest Request)
    : ICommand<FulfilmentResponse>;
public sealed class RecordPackCommandValidator : AbstractValidator<RecordPackCommand>
{
    public RecordPackCommandValidator()
    {
        RuleFor(x => x.FulfilmentId).NotEmpty();
        RuleFor(x => x.Request.CartonCount).GreaterThan(0);
    }
}
public sealed class RecordPackCommandHandler
    : IRequestHandler<RecordPackCommand, Result<FulfilmentResponse>>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IUnitOfWork _uow;
    public RecordPackCommandHandler(IFulfilmentRepository fulfilments, IUnitOfWork uow)
    { _fulfilments = fulfilments; _uow = uow; }

    public async Task<Result<FulfilmentResponse>> Handle(RecordPackCommand cmd, CancellationToken ct)
    {
        var fulfilment = await _fulfilments.GetByIdAsync(cmd.FulfilmentId, ct);
        if (fulfilment is null) return Result<FulfilmentResponse>.Failure(Errors.NotFound("Fulfilment"));
        var recorded = fulfilment.RecordPack(cmd.Request.CartonCount, cmd.Request.WeightKg,
            cmd.Request.Dimensions, cmd.Request.Note);
        if (recorded.IsFailure) return Result<FulfilmentResponse>.Failure(recorded.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<FulfilmentResponse>.Success(FulfilmentResponse.From(fulfilment));
    }
}

/// <summary>
/// Records picked qty per fulfilment line (S-E7.6): ordered qty stays on
/// the line, short-pick needs a reason, so a warehouse shortfall is
/// visible to Orders before dispatch instead of silently shipping less.
/// </summary>
public sealed record RecordPickCommand(Guid FulfilmentId, RecordPickRequest Request)
    : ICommand<FulfilmentResponse>;
public sealed class RecordPickCommandValidator : AbstractValidator<RecordPickCommand>
{
    public RecordPickCommandValidator() => RuleFor(x => x.FulfilmentId).NotEmpty();
}
public sealed class RecordPickCommandHandler
    : IRequestHandler<RecordPickCommand, Result<FulfilmentResponse>>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IFulfilmentLineRepository _lines;
    private readonly IUnitOfWork _uow;
    public RecordPickCommandHandler(IFulfilmentRepository fulfilments,
        IFulfilmentLineRepository lines, IUnitOfWork uow)
    { _fulfilments = fulfilments; _lines = lines; _uow = uow; }

    public async Task<Result<FulfilmentResponse>> Handle(RecordPickCommand cmd, CancellationToken ct)
    {
        var fulfilment = await _fulfilments.GetByIdAsync(cmd.FulfilmentId, ct);
        if (fulfilment is null) return Result<FulfilmentResponse>.Failure(Errors.NotFound("Fulfilment"));
        if (fulfilment.Status is not (Domain.Fulfilment.Draft or Domain.Fulfilment.Picked))
            return Result<FulfilmentResponse>.Failure(Errors.Validation(
                $"Pick can only be recorded before packing (current status: {fulfilment.Status})."));
        foreach (var pick in cmd.Request.Lines)
        {
            var line = await _lines.GetByIdAsync(pick.FulfilmentLineId, ct);
            if (line is null || line.FulfilmentId != cmd.FulfilmentId)
                return Result<FulfilmentResponse>.Failure(Errors.NotFound("FulfilmentLine"));
            var recorded = line.RecordPick(pick.QtyPicked, pick.ShortReason);
            if (recorded.IsFailure) return Result<FulfilmentResponse>.Failure(recorded.Error!);
        }
        await _uow.SaveChangesAsync(ct);
        return Result<FulfilmentResponse>.Success(FulfilmentResponse.From(fulfilment));
    }
}

/// <summary>
/// Dispatch documentation (S-E7.7): challan + manifest numbers derived
/// server-side, vehicle/driver/route recorded, shipping-label data on the
/// response. AWB/e-way stay placeholder (NOT_CONFIGURED) until a carrier
/// is frozen in Integration — never invented.
/// </summary>
public sealed record CreateDispatchDocumentCommand(Guid FulfilmentId,
    CreateDispatchDocumentRequest Request) : ICommand<DispatchDocumentResponse>;
public sealed class CreateDispatchDocumentCommandValidator
    : AbstractValidator<CreateDispatchDocumentCommand>
{
    public CreateDispatchDocumentCommandValidator() => RuleFor(x => x.FulfilmentId).NotEmpty();
}
public sealed class CreateDispatchDocumentCommandHandler
    : IRequestHandler<CreateDispatchDocumentCommand, Result<DispatchDocumentResponse>>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IDispatchDocumentRepository _documents;
    private readonly IUnitOfWork _uow;
    public CreateDispatchDocumentCommandHandler(IFulfilmentRepository fulfilments,
        IDispatchDocumentRepository documents, IUnitOfWork uow)
    { _fulfilments = fulfilments; _documents = documents; _uow = uow; }

    public async Task<Result<DispatchDocumentResponse>> Handle(
        CreateDispatchDocumentCommand cmd, CancellationToken ct)
    {
        var fulfilment = await _fulfilments.GetByIdAsync(cmd.FulfilmentId, ct);
        if (fulfilment is null) return Result<DispatchDocumentResponse>.Failure(Errors.NotFound("Fulfilment"));
        if (fulfilment.Status is not (Domain.Fulfilment.Packed or Domain.Fulfilment.Dispatched))
            return Result<DispatchDocumentResponse>.Failure(Errors.Validation(
                $"Dispatch documents need a PACKED or DISPATCHED fulfilment (current status: {fulfilment.Status})."));
        if (await _documents.ExistsAsync(d => d.FulfilmentId == cmd.FulfilmentId, ct))
            return Result<DispatchDocumentResponse>.Failure(Errors.Conflict(
                "Dispatch document already exists for this fulfilment."));
        var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        var suffix = fulfilment.Id.ToString("N")[..6].ToUpperInvariant();
        var created = Domain.DispatchDocument.Create(fulfilment.Id, fulfilment.OrderId,
            $"CHL/{stamp}/{suffix}", $"MAN/{stamp}/{suffix}",
            cmd.Request.VehicleNumber, cmd.Request.DriverName, cmd.Request.DriverPhone,
            cmd.Request.RouteCode, cmd.Request.CarrierCode, cmd.Request.AwbNumber,
            cmd.Request.GatePassNumber);
        if (created.IsFailure) return Result<DispatchDocumentResponse>.Failure(created.Error!);
        _documents.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<DispatchDocumentResponse>.Success(
            DispatchDocumentResponse.From(created.Value!, fulfilment));
    }
}
