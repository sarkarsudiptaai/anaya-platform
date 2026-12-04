using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.JournalEntries;

/// <summary>
/// Deletes a DRAFT journal entry and its lines in one unit of work. A
/// POSTED or REVERSED entry is an audit document and is never deleted —
/// a wrong posting is corrected by reversing it, not by deleting it.
/// </summary>
public sealed record DeleteJournalEntryCommand(Guid JournalEntryId) : ICommand;

public sealed class DeleteJournalEntryCommandValidator
    : AbstractValidator<DeleteJournalEntryCommand>
{
    public DeleteJournalEntryCommandValidator()
    {
        RuleFor(x => x.JournalEntryId).NotEmpty();
    }
}

public sealed class DeleteJournalEntryCommandHandler
    : IRequestHandler<DeleteJournalEntryCommand, Result>
{
    private readonly IJournalEntryRepository _entries;
    private readonly IJournalLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public DeleteJournalEntryCommandHandler(IJournalEntryRepository entries,
        IJournalLineRepository lines, IUnitOfWork uow)
    {
        _entries = entries;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteJournalEntryCommand cmd, CancellationToken ct)
    {
        var entry = await _entries.GetByIdAsync(cmd.JournalEntryId, ct);
        if (entry is null)
        {
            return Result.Failure(Errors.NotFound("JournalEntry"));
        }

        if (entry.Status != Domain.JournalEntry.Draft)
        {
            return Result.Failure(Errors.Validation(
                "Only a DRAFT journal entry can be deleted."));
        }

        var lines = await JournalHelpers.ListAllLinesAsync(_lines, cmd.JournalEntryId, ct);
        foreach (var line in lines)
        {
            _lines.Remove(line);
        }

        _entries.Remove(entry);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
