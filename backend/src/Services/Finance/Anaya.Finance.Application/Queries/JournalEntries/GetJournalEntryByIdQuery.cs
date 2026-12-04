using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.JournalEntries;

public sealed record GetJournalEntryByIdQuery(Guid JournalEntryId)
    : IQuery<JournalEntryResponse>;

public sealed class GetJournalEntryByIdQueryValidator
    : AbstractValidator<GetJournalEntryByIdQuery>
{
    public GetJournalEntryByIdQueryValidator()
    {
        RuleFor(x => x.JournalEntryId).NotEmpty();
    }
}

public sealed class GetJournalEntryByIdQueryHandler
    : IRequestHandler<GetJournalEntryByIdQuery, Result<JournalEntryResponse>>
{
    private readonly IJournalEntryRepository _entries;

    public GetJournalEntryByIdQueryHandler(IJournalEntryRepository entries)
    {
        _entries = entries;
    }

    public async Task<Result<JournalEntryResponse>> Handle(GetJournalEntryByIdQuery query,
        CancellationToken ct)
    {
        var entry = await _entries.GetByIdAsync(query.JournalEntryId, ct);
        if (entry is null)
        {
            return Result<JournalEntryResponse>.Failure(Errors.NotFound("JournalEntry"));
        }

        return Result<JournalEntryResponse>.Success(JournalEntryResponse.From(entry));
    }
}
