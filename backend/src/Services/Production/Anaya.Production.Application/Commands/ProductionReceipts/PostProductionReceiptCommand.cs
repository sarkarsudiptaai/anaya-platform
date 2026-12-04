using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.ProductionReceipts;

/// <summary>
/// Posts finished goods into stock from a work order. The order must be
/// QC_PENDING with a PASS inspection — finished goods are received only after
/// quality check — and the receipt can never push the produced quantity past
/// the planned quantity (over-receipt fails the whole posting, nothing is
/// saved). Outbox <c>ProductionReceiptPosted</c> carries the full posting
/// (work order, finished SKU, quantity, batch) so Inventory can post stock
/// without a follow-up read.
/// </summary>
public sealed record PostProductionReceiptCommand(PostProductionReceiptRequest Request) : ICommand<ProductionReceiptResponse>;

public sealed class PostProductionReceiptCommandValidator : AbstractValidator<PostProductionReceiptCommand>
{
    public PostProductionReceiptCommandValidator()
    {
        RuleFor(x => x.Request.WoId).NotEmpty();
        RuleFor(x => x.Request.FgSkuId).NotEmpty();
        RuleFor(x => x.Request.QtyReceived).GreaterThan(0);
    }
}

public sealed class PostProductionReceiptCommandHandler : IRequestHandler<PostProductionReceiptCommand, Result<ProductionReceiptResponse>>
{
    private readonly IProductionReceiptRepository _receipts;
    private readonly IWorkOrderRepository _workOrders;
    private readonly IQcInspectionRepository _inspections;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public PostProductionReceiptCommandHandler(IProductionReceiptRepository receipts,
        IWorkOrderRepository workOrders, IQcInspectionRepository inspections,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _receipts = receipts;
        _workOrders = workOrders;
        _inspections = inspections;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ProductionReceiptResponse>> Handle(PostProductionReceiptCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var workOrder = await _workOrders.GetByIdAsync(request.WoId, ct);
        if (workOrder is null)
        {
            return Result<ProductionReceiptResponse>.Failure(Errors.Validation("Work order does not exist."));
        }

        if (workOrder.FgSkuId != request.FgSkuId)
        {
            return Result<ProductionReceiptResponse>.Failure(Errors.Validation(
                "FgSkuId does not match the work order's finished SKU."));
        }

        if (workOrder.Status != Domain.WorkOrder.QcPending)
        {
            return Result<ProductionReceiptResponse>.Failure(Errors.Validation(
                $"Production can only be received against a QC_PENDING work order (current status: {workOrder.Status})."));
        }

        var passed = await _inspections.ListAsync(q =>
            q.ReferenceType == Domain.QcInspection.WorkOrderReference
            && q.ReferenceId == workOrder.Id
            && q.Result == Domain.QcInspection.Pass,
            new PaginationParams(1, 1), ct);
        if (passed.Items.Count == 0)
        {
            return Result<ProductionReceiptResponse>.Failure(Errors.Validation(
                "No PASS QC inspection exists for this work order — finished goods are received only after quality check."));
        }

        var created = Domain.ProductionReceipt.Create(request.WoId, request.FgSkuId,
            request.QtyReceived, request.BatchId);
        if (created.IsFailure)
        {
            return Result<ProductionReceiptResponse>.Failure(created.Error!);
        }

        var recorded = workOrder.RecordReceipt(request.QtyReceived);
        if (recorded.IsFailure)
        {
            return Result<ProductionReceiptResponse>.Failure(recorded.Error!);
        }

        var receipt = created.Value!;
        _receipts.Add(receipt);

        await _outbox.AddAsync("ProductionReceipt", receipt.Id, nameof(ProductionReceiptPosted),
            new ProductionReceiptPosted(_tenant.TenantId, receipt.Id, receipt.WoId,
                workOrder.StoreId, receipt.FgSkuId, receipt.QtyReceived, receipt.BatchId,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ProductionReceiptResponse>.Success(ProductionReceiptResponse.From(receipt));
    }
}
