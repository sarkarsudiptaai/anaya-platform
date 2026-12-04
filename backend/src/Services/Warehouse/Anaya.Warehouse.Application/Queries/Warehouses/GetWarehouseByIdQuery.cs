using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.Warehouses;

public sealed record GetWarehouseByIdQuery(Guid WarehouseId) : IQuery<WarehouseResponse>;

public sealed class GetWarehouseByIdQueryValidator : AbstractValidator<GetWarehouseByIdQuery>
{
    public GetWarehouseByIdQueryValidator()
    {
        RuleFor(x => x.WarehouseId).NotEmpty();
    }
}

public sealed class GetWarehouseByIdQueryHandler
    : IRequestHandler<GetWarehouseByIdQuery, Result<WarehouseResponse>>
{
    private readonly IWarehouseRepository _warehouses;

    public GetWarehouseByIdQueryHandler(IWarehouseRepository warehouses)
    {
        _warehouses = warehouses;
    }

    public async Task<Result<WarehouseResponse>> Handle(GetWarehouseByIdQuery query,
        CancellationToken ct)
    {
        var warehouse = await _warehouses.GetByIdAsync(query.WarehouseId, ct);
        if (warehouse is null)
        {
            return Result<WarehouseResponse>.Failure(Errors.NotFound("Warehouse"));
        }

        return Result<WarehouseResponse>.Success(WarehouseResponse.From(warehouse));
    }
}
