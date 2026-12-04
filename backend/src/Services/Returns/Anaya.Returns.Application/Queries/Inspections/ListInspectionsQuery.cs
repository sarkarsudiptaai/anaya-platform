using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Queries.Inspections;

/// <summary>Paged inspections of one return, optionally filtered by result.</summary>
public sealed record ListInspectionsQuery(Guid ReturnId, PaginationParams Paging,
    string? Result) : IQuery<PagedResult<InspectionResponse>>;

public sealed class ListInspectionsQueryValidator : AbstractValidator<ListInspectionsQuery>
{
    public ListInspectionsQueryValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Result).Must(r => r is null || r is Domain.Inspection.Restock
                or Domain.Inspection.Refurbish or Domain.Inspection.Dispose)
            .WithMessage("Result must be RESTOCK, REFURBISH or DISPOSE.");
    }
}

public sealed class ListInspectionsQueryHandler
    : IRequestHandler<ListInspectionsQuery, Result<PagedResult<InspectionResponse>>>
{
    private readonly IReturnRepository _returns;
    private readonly IInspectionRepository _inspections;

    public ListInspectionsQueryHandler(IReturnRepository returns,
        IInspectionRepository inspections)
    {
        _returns = returns;
        _inspections = inspections;
    }

    public async Task<Result<PagedResult<InspectionResponse>>> Handle(
        ListInspectionsQuery query, CancellationToken ct)
    {
        if (await _returns.GetByIdAsync(query.ReturnId, ct) is null)
        {
            return Result<PagedResult<InspectionResponse>>.Failure(Errors.NotFound("Return"));
        }

        var page = await _inspections.ListAsync(i => i.ReturnId == query.ReturnId
                && (query.Result == null || i.Result == query.Result),
            query.Paging, ct);
        return Result<PagedResult<InspectionResponse>>.Success(
            new PagedResult<InspectionResponse>(
                page.Items.Select(InspectionResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
