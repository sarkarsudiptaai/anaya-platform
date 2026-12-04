using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.JournalEntries;

/// <summary>
/// Posts a DRAFT journal entry. The balance rule is enforced here through
/// the domain: the handler sums the entry's lines and the entry refuses to
/// post unless debits equal credits and something actually moves. A posted
/// entry is append-only. Emits <c>JournalEntryPosted</c> with the totals.
/// </summary>
public sealed record PostJournalEntryCommand(Guid JournalEntryId)
    : ICommand<JournalEntryResponse>;

public sealed class PostJournalEntryCommandValidator
    : AbstractValidator<PostJournalEntryCommand>
{
    public PostJournalEntryCommandValidator()
    {
        RuleFor(x => x.JournalEntryId).NotEmpty();
    }
}

public sealed class PostJournalEntryCommandHandler
    : IRequestHandler<PostJournalEntryCommand, Result<JournalEntryResponse>>
{
    private readonly IJournalEntryRepository _entries;
    private readonly IJournalLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public PostJournalEntryCommandHandler(IJournalEntryRepository entries,
        IJournalLineRepository lines, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _entries = entries;
        _lines = lines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<JournalEntryResponse>> Handle(PostJournalEntryCommand cmd,
        CancellationToken ct)
    {
        var entry = await _entries.GetByIdAsync(cmd.JournalEntryId, ct);
        if (entry is null)
        {
            return Result<JournalEntryResponse>.Failure(Errors.NotFound("JournalEntry"));
        }

        var lines = await JournalHelpers.ListAllLinesAsync(_lines, cmd.JournalEntryId, ct);
        var totalDebit = lines.Sum(l => l.Debit);
        var totalCredit = lines.Sum(l => l.Credit);

        var posted = entry.Post(totalDebit, totalCredit);
        if (posted.IsFailure)
        {
            return Result<JournalEntryResponse>.Failure(posted.Error!);
        }

        await _outbox.AddAsync("JournalEntry", entry.Id, nameof(JournalEntryPosted),
            new JournalEntryPosted(_tenant.TenantId, entry.Id, entry.SourceType,
                entry.SourceId, totalDebit, totalCredit,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<JournalEntryResponse>.Success(JournalEntryResponse.From(entry));
    }
}
