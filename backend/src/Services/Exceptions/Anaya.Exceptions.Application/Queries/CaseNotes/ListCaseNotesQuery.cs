using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.CaseNotes;

/// <summary>Notes for one case, paged, newest last (CreatedAt, then Id order).</summary>
public sealed record ListCaseNotesQuery(PaginationParams Paging, Guid CaseId)
    : IQuery<PagedResult<CaseNoteResponse>>;

public sealed class ListCaseNotesQueryValidator
    : AbstractValidator<ListCaseNotesQuery>
{
    public ListCaseNotesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.CaseId).NotEmpty();
    }
}

public sealed class ListCaseNotesQueryHandler
    : IRequestHandler<ListCaseNotesQuery, Result<PagedResult<CaseNoteResponse>>>
{
    private readonly ICaseNoteRepository _notes;

    public ListCaseNotesQueryHandler(ICaseNoteRepository notes)
    {
        _notes = notes;
    }

    public async Task<Result<PagedResult<CaseNoteResponse>>> Handle(
        ListCaseNotesQuery query, CancellationToken ct)
    {
        var page = await _notes.ListAsync(n => n.CaseId == query.CaseId,
            query.Paging, ct);
        return Result<PagedResult<CaseNoteResponse>>.Success(
            new PagedResult<CaseNoteResponse>(
                page.Items.Select(CaseNoteResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
