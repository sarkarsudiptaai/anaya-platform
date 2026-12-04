using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.ByProducts;

/// <summary>
/// Records a by-product made alongside the main finished product. The work
/// order must be IN_PROGRESS or QC_PENDING — by-products are a production-time
/// fact, not something added to a finished order.
/// </summary>
public sealed record RecordByProductCommand(RecordByProductRequest Request) : ICommand<ByProductResponse>;

public sealed class RecordByProductCommandValidator : AbstractValidator<RecordByProductCommand>
{
    public RecordByProductCommandValidator()
    {
        RuleFor(x => x.Request.WoId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
        RuleFor(x => x.Request.Disposal).Must(d => d is Domain.ByProduct.Restock
                or Domain.ByProduct.Scrap or Domain.ByProduct.Return)
            .WithMessage("Disposal must be RESTOCK, SCRAP or RETURN.");
    }
}

public sealed class RecordByProductCommandHandler : IRequestHandler<RecordByProductCommand, Result<ByProductResponse>>
{
    private readonly IByProductRepository _byProducts;
    private readonly IWorkOrderRepository _workOrders;
    private readonly IUnitOfWork _uow;

    public RecordByProductCommandHandler(IByProductRepository byProducts,
        IWorkOrderRepository workOrders, IUnitOfWork uow)
    {
        _byProducts = byProducts;
        _workOrders = workOrders;
        _uow = uow;
    }

    public async Task<Result<ByProductResponse>> Handle(RecordByProductCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var workOrder = await _workOrders.GetByIdAsync(request.WoId, ct);
        if (workOrder is null)
        {
            return Result<ByProductResponse>.Failure(Errors.Validation("Work order does not exist."));
        }

        if (workOrder.Status is not (Domain.WorkOrder.InProgress or Domain.WorkOrder.QcPending))
        {
            return Result<ByProductResponse>.Failure(Errors.Validation(
                $"By-products can only be recorded against an IN_PROGRESS or QC_PENDING work order (current status: {workOrder.Status})."));
        }

        var created = Domain.ByProduct.Create(request.WoId, request.SkuId, request.Qty, request.Disposal);
        if (created.IsFailure)
        {
            return Result<ByProductResponse>.Failure(created.Error!);
        }

        var byProduct = created.Value!;
        _byProducts.Add(byProduct);
        await _uow.SaveChangesAsync(ct);
        return Result<ByProductResponse>.Success(ByProductResponse.From(byProduct));
    }
}
