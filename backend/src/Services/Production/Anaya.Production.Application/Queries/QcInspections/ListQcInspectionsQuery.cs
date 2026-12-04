using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.QcInspections;

/// <summary>Paged QC inspections, filterable by reference (type + id) or result.</summary>
public sealed record ListQcInspectionsQuery(PaginationParams Paging, string? ReferenceType,
    Guid? ReferenceId, string? Result) : IQuery<PagedResult<QcInspectionResponse>>;

public sealed class ListQcInspectionsQueryValidator : AbstractValidator<ListQcInspectionsQuery>
{
    public ListQcInspectionsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.ReferenceType).MaximumLength(64).When(x => x.ReferenceType is not null);
        RuleFor(x => x.ReferenceId).NotEmpty().When(x => x.ReferenceId.HasValue);
        RuleFor(x => x.Result).Must(r => r is null
                or Domain.QcInspection.Pass or Domain.QcInspection.Fail or Domain.QcInspection.Hold)
            .WithMessage("Result must be PASS, FAIL or HOLD.")
            .When(x => x.Result is not null);
    }
}

public sealed class ListQcInspectionsQueryHandler : IRequestHandler<ListQcInspectionsQuery, Result<PagedResult<QcInspectionResponse>>>
{
    private readonly IQcInspectionRepository _inspections;

    public ListQcInspectionsQueryHandler(IQcInspectionRepository inspections)
    {
        _inspections = inspections;
    }

    public async Task<Result<PagedResult<QcInspectionResponse>>> Handle(ListQcInspectionsQuery query, CancellationToken ct)
    {
        var page = await _inspections.ListAsync(i =>
            (query.ReferenceType == null || i.ReferenceType == query.ReferenceType)
            && (!query.ReferenceId.HasValue || i.ReferenceId == query.ReferenceId.Value)
            && (query.Result == null || i.Result == query.Result),
            query.Paging, ct);
        return Result<PagedResult<QcInspectionResponse>>.Success(new PagedResult<QcInspectionResponse>(
            page.Items.Select(QcInspectionResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
