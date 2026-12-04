using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.JournalEntries;

/// <summary>
/// Marks a POSTED journal entry REVERSED. This only changes the status —
/// the reversing entry itself is a separate journal entry the caller
/// creates, with the debits and credits swapped, SourceType
/// "JOURNAL_REVERSAL" and SourceId = this entry's id (the DDL carries no
/// reversal fields, so no link is stored here). Emits
/// <c>JournalEntryReversed</c>.
/// </summary>
public sealed record ReverseJournalEntryCommand(Guid JournalEntryId)
    : ICommand<JournalEntryResponse>;

public sealed class ReverseJournalEntryCommandValidator
    : AbstractValidator<ReverseJournalEntryCommand>
{
    public ReverseJournalEntryCommandValidator()
    {
        RuleFor(x => x.JournalEntryId).NotEmpty();
    }
}

public sealed class ReverseJournalEntryCommandHandler
    : IRequestHandler<ReverseJournalEntryCommand, Result<JournalEntryResponse>>
{
    private readonly IJournalEntryRepository _entries;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ReverseJournalEntryCommandHandler(IJournalEntryRepository entries,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _entries = entries;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<JournalEntryResponse>> Handle(ReverseJournalEntryCommand cmd,
        CancellationToken ct)
    {
        var entry = await _entries.GetByIdAsync(cmd.JournalEntryId, ct);
        if (entry is null)
        {
            return Result<JournalEntryResponse>.Failure(Errors.NotFound("JournalEntry"));
        }

        var reversed = entry.Reverse();
        if (reversed.IsFailure)
        {
            return Result<JournalEntryResponse>.Failure(reversed.Error!);
        }

        await _outbox.AddAsync("JournalEntry", entry.Id, nameof(JournalEntryReversed),
            new JournalEntryReversed(_tenant.TenantId, entry.Id, entry.SourceType,
                entry.SourceId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<JournalEntryResponse>.Success(JournalEntryResponse.From(entry));
    }
}
