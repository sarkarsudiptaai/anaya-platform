using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Queries.Tenants;

public sealed record GetTenantQuery(Guid TenantId) : IQuery<TenantDto>;

public sealed class GetTenantQueryValidator : AbstractValidator<GetTenantQuery>
{
    public GetTenantQueryValidator()
    {
        RuleFor(x => x.TenantId).NotEmpty();
    }
}

public sealed class GetTenantQueryHandler : IRequestHandler<GetTenantQuery, Result<TenantDto>>
{
    private readonly IRepository<Tenant> _tenants;

    public GetTenantQueryHandler(IRepository<Tenant> tenants)
    {
        _tenants = tenants;
    }

    public async Task<Result<TenantDto>> Handle(GetTenantQuery query, CancellationToken ct)
    {
        var tenant = await _tenants.GetByIdAsync(query.TenantId, ct);
        return tenant is null
            ? Result<TenantDto>.Failure(Errors.NotFound($"Tenant {query.TenantId}"))
            : Result<TenantDto>.Success(TenantDto.From(tenant));
    }
}

public sealed record ListTenantsQuery(PaginationParams Paging) : IQuery<PagedResult<TenantDto>>;

public sealed class ListTenantsQueryValidator : AbstractValidator<ListTenantsQuery>
{
    public ListTenantsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListTenantsQueryHandler : IRequestHandler<ListTenantsQuery, Result<PagedResult<TenantDto>>>
{
    private readonly IRepository<Tenant> _tenants;

    public ListTenantsQueryHandler(IRepository<Tenant> tenants)
    {
        _tenants = tenants;
    }

    public async Task<Result<PagedResult<TenantDto>>> Handle(ListTenantsQuery query, CancellationToken ct)
    {
        var page = await _tenants.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<TenantDto>>.Success(new PagedResult<TenantDto>(
            page.Items.Select(TenantDto.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
