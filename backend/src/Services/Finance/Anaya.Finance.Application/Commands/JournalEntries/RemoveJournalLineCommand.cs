using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.JournalEntries;

/// <summary>
/// Removes a line from a DRAFT journal entry. Lines are never edited —
/// remove and re-add. Only a DRAFT entry's lines can be removed.
/// </summary>
public sealed record RemoveJournalLineCommand(Guid JournalEntryId, Guid JournalLineId)
    : ICommand;

public sealed class RemoveJournalLineCommandValidator
    : AbstractValidator<RemoveJournalLineCommand>
{
    public RemoveJournalLineCommandValidator()
    {
        RuleFor(x => x.JournalEntryId).NotEmpty();
        RuleFor(x => x.JournalLineId).NotEmpty();
    }
}

public sealed class RemoveJournalLineCommandHandler
    : IRequestHandler<RemoveJournalLineCommand, Result>
{
    private readonly IJournalEntryRepository _entries;
    private readonly IJournalLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public RemoveJournalLineCommandHandler(IJournalEntryRepository entries,
        IJournalLineRepository lines, IUnitOfWork uow)
    {
        _entries = entries;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result> Handle(RemoveJournalLineCommand cmd, CancellationToken ct)
    {
        var entry = await _entries.GetByIdAsync(cmd.JournalEntryId, ct);
        if (entry is null)
        {
            return Result.Failure(Errors.NotFound("JournalEntry"));
        }

        if (entry.Status != Domain.JournalEntry.Draft)
        {
            return Result.Failure(Errors.Validation(
                "Lines can only be removed from a DRAFT journal entry."));
        }

        var line = await _lines.GetByIdAsync(cmd.JournalLineId, ct);
        if (line is null || line.JournalEntryId != cmd.JournalEntryId)
        {
            return Result.Failure(Errors.NotFound("JournalLine"));
        }

        _lines.Remove(line);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
