using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.StorageLocations;

/// <summary>Paged storage-location list, filterable by warehouse or zone.</summary>
public sealed record ListStorageLocationsQuery(PaginationParams Paging, Guid? WarehouseId,
    string? Zone) : IQuery<PagedResult<StorageLocationResponse>>;

public sealed class ListStorageLocationsQueryValidator
    : AbstractValidator<ListStorageLocationsQuery>
{
    public ListStorageLocationsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.WarehouseId).NotEmpty().When(x => x.WarehouseId.HasValue);
    }
}

public sealed class ListStorageLocationsQueryHandler
    : IRequestHandler<ListStorageLocationsQuery, Result<PagedResult<StorageLocationResponse>>>
{
    private readonly IStorageLocationRepository _locations;

    public ListStorageLocationsQueryHandler(IStorageLocationRepository locations)
    {
        _locations = locations;
    }

    public async Task<Result<PagedResult<StorageLocationResponse>>> Handle(
        ListStorageLocationsQuery query, CancellationToken ct)
    {
        var page = await _locations.ListAsync(l =>
            (!query.WarehouseId.HasValue || l.WarehouseId == query.WarehouseId.Value)
            && (query.Zone == null || l.Zone == query.Zone),
            query.Paging, ct);
        return Result<PagedResult<StorageLocationResponse>>.Success(
            new PagedResult<StorageLocationResponse>(
                page.Items.Select(StorageLocationResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
