using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.ProductionCosts;

/// <summary>
/// Records the cost of one work order, split into material, labour and
/// overhead. One cost record per work order — a second record is a conflict,
/// update the existing one instead. The total is always the sum of the three
/// parts, computed by the domain, never supplied. Costing basis defaults to
/// WEIGHTED_AVERAGE per Gate G1.
/// </summary>
public sealed record RecordProductionCostCommand(RecordProductionCostRequest Request) : ICommand<ProductionCostResponse>;

public sealed class RecordProductionCostCommandValidator : AbstractValidator<RecordProductionCostCommand>
{
    public RecordProductionCostCommandValidator()
    {
        RuleFor(x => x.Request.WoId).NotEmpty();
        RuleFor(x => x.Request.MaterialCost).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.LabourCost).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.OverheadCost).GreaterThanOrEqualTo(0);
    }
}

public sealed class RecordProductionCostCommandHandler : IRequestHandler<RecordProductionCostCommand, Result<ProductionCostResponse>>
{
    private readonly IProductionCostRepository _costs;
    private readonly IWorkOrderRepository _workOrders;
    private readonly IUnitOfWork _uow;

    public RecordProductionCostCommandHandler(IProductionCostRepository costs,
        IWorkOrderRepository workOrders, IUnitOfWork uow)
    {
        _costs = costs;
        _workOrders = workOrders;
        _uow = uow;
    }

    public async Task<Result<ProductionCostResponse>> Handle(RecordProductionCostCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (!await _workOrders.ExistsAsync(w => w.Id == request.WoId, ct))
        {
            return Result<ProductionCostResponse>.Failure(Errors.Validation("Work order does not exist."));
        }

        if (await _costs.ExistsAsync(c => c.WoId == request.WoId, ct))
        {
            return Result<ProductionCostResponse>.Failure(Errors.Conflict(
                "A cost record already exists for this work order — update it instead."));
        }

        var created = Domain.ProductionCost.Create(request.WoId, request.MaterialCost,
            request.LabourCost, request.OverheadCost, request.CostingBasis);
        if (created.IsFailure)
        {
            return Result<ProductionCostResponse>.Failure(created.Error!);
        }

        var cost = created.Value!;
        _costs.Add(cost);
        await _uow.SaveChangesAsync(ct);
        return Result<ProductionCostResponse>.Success(ProductionCostResponse.From(cost));
    }
}
