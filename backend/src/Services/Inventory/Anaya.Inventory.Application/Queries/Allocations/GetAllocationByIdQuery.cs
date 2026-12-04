using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Allocations;

public sealed record GetAllocationByIdQuery(Guid AllocationId) : IQuery<StockAllocationResponse>;

public sealed class GetAllocationByIdQueryValidator : AbstractValidator<GetAllocationByIdQuery>
{
    public GetAllocationByIdQueryValidator()
    {
        RuleFor(x => x.AllocationId).NotEmpty();
    }
}

public sealed class GetAllocationByIdQueryHandler : IRequestHandler<GetAllocationByIdQuery, Result<StockAllocationResponse>>
{
    private readonly IStockAllocationRepository _allocations;

    public GetAllocationByIdQueryHandler(IStockAllocationRepository allocations)
    {
        _allocations = allocations;
    }

    public async Task<Result<StockAllocationResponse>> Handle(GetAllocationByIdQuery query, CancellationToken ct)
    {
        var allocation = await _allocations.GetByIdAsync(query.AllocationId, ct);
        if (allocation is null)
        {
            return Result<StockAllocationResponse>.Failure(Errors.NotFound("StockAllocation"));
        }

        return Result<StockAllocationResponse>.Success(StockAllocationResponse.From(allocation));
    }
}
