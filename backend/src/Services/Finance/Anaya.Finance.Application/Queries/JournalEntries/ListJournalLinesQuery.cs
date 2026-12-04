using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.JournalEntries;

/// <summary>Paged lines of one journal entry (404 when the entry is missing).</summary>
public sealed record ListJournalLinesQuery(Guid JournalEntryId, PaginationParams Paging)
    : IQuery<PagedResult<JournalLineResponse>>;

public sealed class ListJournalLinesQueryValidator
    : AbstractValidator<ListJournalLinesQuery>
{
    public ListJournalLinesQueryValidator()
    {
        RuleFor(x => x.JournalEntryId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListJournalLinesQueryHandler
    : IRequestHandler<ListJournalLinesQuery, Result<PagedResult<JournalLineResponse>>>
{
    private readonly IJournalEntryRepository _entries;
    private readonly IJournalLineRepository _lines;

    public ListJournalLinesQueryHandler(IJournalEntryRepository entries,
        IJournalLineRepository lines)
    {
        _entries = entries;
        _lines = lines;
    }

    public async Task<Result<PagedResult<JournalLineResponse>>> Handle(
        ListJournalLinesQuery query, CancellationToken ct)
    {
        if (await _entries.GetByIdAsync(query.JournalEntryId, ct) is null)
        {
            return Result<PagedResult<JournalLineResponse>>.Failure(
                Errors.NotFound("JournalEntry"));
        }

        var page = await _lines.ListAsync(l => l.JournalEntryId == query.JournalEntryId,
            query.Paging, ct);
        return Result<PagedResult<JournalLineResponse>>.Success(
            new PagedResult<JournalLineResponse>(
                page.Items.Select(JournalLineResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
