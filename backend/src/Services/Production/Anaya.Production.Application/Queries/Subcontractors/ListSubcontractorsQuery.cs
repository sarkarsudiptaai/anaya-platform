using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.Subcontractors;

/// <summary>Paged subcontractors, filterable by status.</summary>
public sealed record ListSubcontractorsQuery(PaginationParams Paging, string? Status) : IQuery<PagedResult<SubcontractorResponse>>;

public sealed class ListSubcontractorsQueryValidator : AbstractValidator<ListSubcontractorsQuery>
{
    public ListSubcontractorsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Subcontractor.Active or Domain.Subcontractor.Inactive)
            .WithMessage("Status must be ACTIVE or INACTIVE.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListSubcontractorsQueryHandler : IRequestHandler<ListSubcontractorsQuery, Result<PagedResult<SubcontractorResponse>>>
{
    private readonly ISubcontractorRepository _subcontractors;

    public ListSubcontractorsQueryHandler(ISubcontractorRepository subcontractors)
    {
        _subcontractors = subcontractors;
    }

    public async Task<Result<PagedResult<SubcontractorResponse>>> Handle(ListSubcontractorsQuery query, CancellationToken ct)
    {
        var page = await _subcontractors.ListAsync(s =>
            query.Status == null || s.Status == query.Status,
            query.Paging, ct);
        return Result<PagedResult<SubcontractorResponse>>.Success(new PagedResult<SubcontractorResponse>(
            page.Items.Select(SubcontractorResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
