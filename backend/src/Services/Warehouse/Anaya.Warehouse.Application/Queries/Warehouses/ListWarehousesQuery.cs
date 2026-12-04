using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.Warehouses;

/// <summary>Paged warehouse list, filterable by the store it serves.</summary>
public sealed record ListWarehousesQuery(PaginationParams Paging, Guid? StoreId)
    : IQuery<PagedResult<WarehouseResponse>>;

public sealed class ListWarehousesQueryValidator : AbstractValidator<ListWarehousesQuery>
{
    public ListWarehousesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
    }
}

public sealed class ListWarehousesQueryHandler
    : IRequestHandler<ListWarehousesQuery, Result<PagedResult<WarehouseResponse>>>
{
    private readonly IWarehouseRepository _warehouses;

    public ListWarehousesQueryHandler(IWarehouseRepository warehouses)
    {
        _warehouses = warehouses;
    }

    public async Task<Result<PagedResult<WarehouseResponse>>> Handle(ListWarehousesQuery query,
        CancellationToken ct)
    {
        var page = await _warehouses.ListAsync(w =>
            (!query.StoreId.HasValue || w.StoreId == query.StoreId.Value),
            query.Paging, ct);
        return Result<PagedResult<WarehouseResponse>>.Success(new PagedResult<WarehouseResponse>(
            page.Items.Select(WarehouseResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
