using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.JournalEntries;

/// <summary>
/// Paged journal entry list, filterable by status, source type and source id.
/// </summary>
public sealed record ListJournalEntriesQuery(PaginationParams Paging, string? Status,
    string? SourceType, Guid? SourceId) : IQuery<PagedResult<JournalEntryResponse>>;

public sealed class ListJournalEntriesQueryValidator
    : AbstractValidator<ListJournalEntriesQuery>
{
    public ListJournalEntriesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.JournalEntry.Draft or Domain.JournalEntry.Posted
                or Domain.JournalEntry.Reversed)
            .WithMessage("Status must be DRAFT, POSTED or REVERSED.");
        RuleFor(x => x.SourceType).MaximumLength(64)
            .When(x => x.SourceType is not null);
        RuleFor(x => x.SourceId).NotEmpty().When(x => x.SourceId.HasValue);
    }
}

public sealed class ListJournalEntriesQueryHandler
    : IRequestHandler<ListJournalEntriesQuery, Result<PagedResult<JournalEntryResponse>>>
{
    private readonly IJournalEntryRepository _entries;

    public ListJournalEntriesQueryHandler(IJournalEntryRepository entries)
    {
        _entries = entries;
    }

    public async Task<Result<PagedResult<JournalEntryResponse>>> Handle(
        ListJournalEntriesQuery query, CancellationToken ct)
    {
        var page = await _entries.ListAsync(e =>
            (query.Status == null || e.Status == query.Status)
            && (query.SourceType == null || e.SourceType == query.SourceType)
            && (query.SourceId == null || e.SourceId == query.SourceId),
            query.Paging, ct);
        return Result<PagedResult<JournalEntryResponse>>.Success(
            new PagedResult<JournalEntryResponse>(
                page.Items.Select(JournalEntryResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
