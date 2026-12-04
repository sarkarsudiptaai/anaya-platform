using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Queries.Stores;

public sealed record GetStoreQuery(Guid StoreId) : IQuery<StoreDto>;

public sealed class GetStoreQueryValidator : AbstractValidator<GetStoreQuery>
{
    public GetStoreQueryValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
    }
}

public sealed class GetStoreQueryHandler : IRequestHandler<GetStoreQuery, Result<StoreDto>>
{
    private readonly IRepository<Store> _stores;

    public GetStoreQueryHandler(IRepository<Store> stores)
    {
        _stores = stores;
    }

    public async Task<Result<StoreDto>> Handle(GetStoreQuery query, CancellationToken ct)
    {
        var store = await _stores.GetByIdAsync(query.StoreId, ct);
        return store is null
            ? Result<StoreDto>.Failure(Errors.NotFound($"Store {query.StoreId}"))
            : Result<StoreDto>.Success(StoreDto.From(store));
    }
}

public sealed record ListStoresQuery(PaginationParams Paging) : IQuery<PagedResult<StoreDto>>;

public sealed class ListStoresQueryValidator : AbstractValidator<ListStoresQuery>
{
    public ListStoresQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListStoresQueryHandler : IRequestHandler<ListStoresQuery, Result<PagedResult<StoreDto>>>
{
    private readonly IRepository<Store> _stores;

    public ListStoresQueryHandler(IRepository<Store> stores)
    {
        _stores = stores;
    }

    public async Task<Result<PagedResult<StoreDto>>> Handle(ListStoresQuery query, CancellationToken ct)
    {
        var page = await _stores.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<StoreDto>>.Success(new PagedResult<StoreDto>(
            page.Items.Select(StoreDto.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
