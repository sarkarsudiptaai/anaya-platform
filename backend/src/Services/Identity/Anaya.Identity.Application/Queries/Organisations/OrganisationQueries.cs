using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Queries.Organisations;

public sealed record GetOrganisationQuery(Guid OrganisationId) : IQuery<OrganisationDto>;

public sealed class GetOrganisationQueryValidator : AbstractValidator<GetOrganisationQuery>
{
    public GetOrganisationQueryValidator()
    {
        RuleFor(x => x.OrganisationId).NotEmpty();
    }
}

public sealed class GetOrganisationQueryHandler : IRequestHandler<GetOrganisationQuery, Result<OrganisationDto>>
{
    private readonly IRepository<Organisation> _organisations;

    public GetOrganisationQueryHandler(IRepository<Organisation> organisations)
    {
        _organisations = organisations;
    }

    public async Task<Result<OrganisationDto>> Handle(GetOrganisationQuery query, CancellationToken ct)
    {
        var organisation = await _organisations.GetByIdAsync(query.OrganisationId, ct);
        return organisation is null
            ? Result<OrganisationDto>.Failure(Errors.NotFound($"Organisation {query.OrganisationId}"))
            : Result<OrganisationDto>.Success(OrganisationDto.From(organisation));
    }
}

public sealed record ListOrganisationsQuery(PaginationParams Paging) : IQuery<PagedResult<OrganisationDto>>;

public sealed class ListOrganisationsQueryValidator : AbstractValidator<ListOrganisationsQuery>
{
    public ListOrganisationsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListOrganisationsQueryHandler
    : IRequestHandler<ListOrganisationsQuery, Result<PagedResult<OrganisationDto>>>
{
    private readonly IRepository<Organisation> _organisations;

    public ListOrganisationsQueryHandler(IRepository<Organisation> organisations)
    {
        _organisations = organisations;
    }

    public async Task<Result<PagedResult<OrganisationDto>>> Handle(ListOrganisationsQuery query,
        CancellationToken ct)
    {
        var page = await _organisations.ListAsync(null, query.Paging, ct);
        return Result<PagedResult<OrganisationDto>>.Success(new PagedResult<OrganisationDto>(
            page.Items.Select(OrganisationDto.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
