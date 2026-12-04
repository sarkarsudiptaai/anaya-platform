using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.JournalEntries;

/// <summary>
/// Updates a DRAFT journal entry's narration and date. A POSTED or REVERSED
/// entry never changes — the handler returns 400 through the domain guard.
/// </summary>
public sealed record UpdateJournalEntryCommand(Guid JournalEntryId,
    UpdateJournalEntryRequest Request) : ICommand<JournalEntryResponse>;

public sealed class UpdateJournalEntryCommandValidator
    : AbstractValidator<UpdateJournalEntryCommand>
{
    public UpdateJournalEntryCommandValidator()
    {
        RuleFor(x => x.JournalEntryId).NotEmpty();
        RuleFor(x => x.Request.Narration).MaximumLength(500)
            .When(x => x.Request.Narration is not null);
        RuleFor(x => x.Request.EntryDate).NotEqual(default(DateOnly));
    }
}

public sealed class UpdateJournalEntryCommandHandler
    : IRequestHandler<UpdateJournalEntryCommand, Result<JournalEntryResponse>>
{
    private readonly IJournalEntryRepository _entries;
    private readonly IUnitOfWork _uow;

    public UpdateJournalEntryCommandHandler(IJournalEntryRepository entries, IUnitOfWork uow)
    {
        _entries = entries;
        _uow = uow;
    }

    public async Task<Result<JournalEntryResponse>> Handle(UpdateJournalEntryCommand cmd,
        CancellationToken ct)
    {
        var entry = await _entries.GetByIdAsync(cmd.JournalEntryId, ct);
        if (entry is null)
        {
            return Result<JournalEntryResponse>.Failure(Errors.NotFound("JournalEntry"));
        }

        var updated = entry.Update(cmd.Request.Narration, cmd.Request.EntryDate);
        if (updated.IsFailure)
        {
            return Result<JournalEntryResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<JournalEntryResponse>.Success(JournalEntryResponse.From(entry));
    }
}
