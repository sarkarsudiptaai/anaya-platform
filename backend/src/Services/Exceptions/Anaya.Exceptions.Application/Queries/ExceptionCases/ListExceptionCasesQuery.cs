using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.ExceptionCases;

/// <summary>
/// Paged case list, filterable by source type/id, status and assignee.
/// </summary>
public sealed record ListExceptionCasesQuery(PaginationParams Paging,
    string? SourceType, Guid? SourceId, string? Status, Guid? AssignedTo)
    : IQuery<PagedResult<ExceptionCaseResponse>>;

public sealed class ListExceptionCasesQueryValidator
    : AbstractValidator<ListExceptionCasesQuery>
{
    public ListExceptionCasesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.ExceptionCase.Open or Domain.ExceptionCase.Investigating
                or Domain.ExceptionCase.Resolved or Domain.ExceptionCase.Closed)
            .WithMessage("Status must be OPEN, INVESTIGATING, RESOLVED or CLOSED.");
    }
}

public sealed class ListExceptionCasesQueryHandler
    : IRequestHandler<ListExceptionCasesQuery,
        Result<PagedResult<ExceptionCaseResponse>>>
{
    private readonly IExceptionCaseRepository _cases;

    public ListExceptionCasesQueryHandler(IExceptionCaseRepository cases)
    {
        _cases = cases;
    }

    public async Task<Result<PagedResult<ExceptionCaseResponse>>> Handle(
        ListExceptionCasesQuery query, CancellationToken ct)
    {
        var page = await _cases.ListAsync(c =>
            (query.SourceType == null || c.SourceType == query.SourceType)
            && (query.SourceId == null || c.SourceId == query.SourceId)
            && (query.Status == null || c.Status == query.Status)
            && (query.AssignedTo == null || c.AssignedTo == query.AssignedTo),
            query.Paging, ct);
        return Result<PagedResult<ExceptionCaseResponse>>.Success(
            new PagedResult<ExceptionCaseResponse>(
                page.Items.Select(ExceptionCaseResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
