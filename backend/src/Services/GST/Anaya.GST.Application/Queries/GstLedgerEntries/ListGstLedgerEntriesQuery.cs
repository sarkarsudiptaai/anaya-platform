using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.GstLedgerEntries;

/// <summary>
/// Paged GST ledger list, filterable by document and period.
/// </summary>
public sealed record ListGstLedgerEntriesQuery(PaginationParams Paging, Guid? DocumentId,
    string? DocumentType, string? Period)
    : IQuery<PagedResult<GstLedgerEntryResponse>>;

public sealed class ListGstLedgerEntriesQueryValidator
    : AbstractValidator<ListGstLedgerEntriesQuery>
{
    public ListGstLedgerEntriesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.DocumentId).NotEmpty().When(x => x.DocumentId.HasValue);
    }
}

public sealed class ListGstLedgerEntriesQueryHandler
    : IRequestHandler<ListGstLedgerEntriesQuery, Result<PagedResult<GstLedgerEntryResponse>>>
{
    private readonly IGstLedgerEntryRepository _entries;

    public ListGstLedgerEntriesQueryHandler(IGstLedgerEntryRepository entries)
    {
        _entries = entries;
    }

    public async Task<Result<PagedResult<GstLedgerEntryResponse>>> Handle(
        ListGstLedgerEntriesQuery query, CancellationToken ct)
    {
        var page = await _entries.ListAsync(e =>
            (query.DocumentId == null || e.DocumentId == query.DocumentId)
            && (query.DocumentType == null || e.DocumentType == query.DocumentType)
            && (query.Period == null || e.Period == query.Period),
            query.Paging, ct);
        return Result<PagedResult<GstLedgerEntryResponse>>.Success(
            new PagedResult<GstLedgerEntryResponse>(
                page.Items.Select(GstLedgerEntryResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
