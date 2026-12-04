using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.ProductionCosts;

/// <summary>Revises a work order's recorded cost. The total is recomputed as the sum of the three parts.</summary>
public sealed record UpdateProductionCostCommand(Guid ProductionCostId, UpdateProductionCostRequest Request) : ICommand<ProductionCostResponse>;

public sealed class UpdateProductionCostCommandValidator : AbstractValidator<UpdateProductionCostCommand>
{
    public UpdateProductionCostCommandValidator()
    {
        RuleFor(x => x.ProductionCostId).NotEmpty();
        RuleFor(x => x.Request.MaterialCost).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.LabourCost).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.OverheadCost).GreaterThanOrEqualTo(0);
    }
}

public sealed class UpdateProductionCostCommandHandler : IRequestHandler<UpdateProductionCostCommand, Result<ProductionCostResponse>>
{
    private readonly IProductionCostRepository _costs;
    private readonly IUnitOfWork _uow;

    public UpdateProductionCostCommandHandler(IProductionCostRepository costs, IUnitOfWork uow)
    {
        _costs = costs;
        _uow = uow;
    }

    public async Task<Result<ProductionCostResponse>> Handle(UpdateProductionCostCommand cmd, CancellationToken ct)
    {
        var cost = await _costs.GetByIdAsync(cmd.ProductionCostId, ct);
        if (cost is null)
        {
            return Result<ProductionCostResponse>.Failure(Errors.NotFound($"Production cost {cmd.ProductionCostId} was not found."));
        }

        var updated = cost.Update(cmd.Request.MaterialCost, cmd.Request.LabourCost, cmd.Request.OverheadCost);
        if (updated.IsFailure)
        {
            return Result<ProductionCostResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ProductionCostResponse>.Success(ProductionCostResponse.From(cost));
    }
}
