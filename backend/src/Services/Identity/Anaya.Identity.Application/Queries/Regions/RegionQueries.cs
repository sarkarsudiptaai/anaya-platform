using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Queries.Regions;

public sealed record GetRegionQuery(Guid RegionId) : IQuery<RegionDto>;

public sealed class GetRegionQueryValidator : AbstractValidator<GetRegionQuery>
{
    public GetRegionQueryValidator()
    {
        RuleFor(x => x.RegionId).NotEmpty();
    }
}

public sealed class GetRegionQueryHandler : IRequestHandler<GetRegionQuery, Result<RegionDto>>
{
    private readonly IRepository<Region> _regions;

    public GetRegionQueryHandler(IRepository<Region> regions)
    {
        _regions = regions;
    }

    public async Task<Result<RegionDto>> Handle(GetRegionQuery query, CancellationToken ct)
    {
        var region = await _regions.GetByIdAsync(query.RegionId, ct);
        return region is null
            ? Result<RegionDto>.Failure(Errors.NotFound($"Region {query.RegionId}"))
            : Result<RegionDto>.Success(RegionDto.From(region));
    }
}

public sealed record ListRegionsQuery(PaginationParams Paging) : IQuery<PagedResult<RegionDto>>;

public sealed class ListRegionsQueryValidator : AbstractValidator<ListRegionsQuery>
{
    public ListRegionsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListRegionsQueryHandler : IRequestHandler<ListRegionsQuery, Result<PagedResult<RegionDto>>>
{
    private readonly IRepository<Region> _regions;

    public ListRegionsQueryHandler(IRepository<Region> regions)
    {
        _regions = regions;
    }

    public async Task<Result<PagedResult<RegionDto>>> Handle(ListRegionsQuery query, CancellationToken ct)
    {
        var page = await _regions.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<RegionDto>>.Success(new PagedResult<RegionDto>(
            page.Items.Select(RegionDto.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
