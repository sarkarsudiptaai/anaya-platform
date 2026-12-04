using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.JournalEntries;

/// <summary>
/// Adds one debit or credit line to a DRAFT journal entry. The GL account
/// must exist and be ACTIVE — an INACTIVE account cannot take new postings.
/// Lines are never edited: they are removed and re-added. No outbox event —
/// the line is part of the DRAFT entry, and the posting event fires on Post.
/// </summary>
public sealed record AddJournalLineCommand(Guid JournalEntryId, AddJournalLineRequest Request)
    : ICommand<JournalLineResponse>;

public sealed class AddJournalLineCommandValidator : AbstractValidator<AddJournalLineCommand>
{
    public AddJournalLineCommandValidator()
    {
        RuleFor(x => x.JournalEntryId).NotEmpty();
        RuleFor(x => x.Request.GlAccountId).NotEmpty();
        RuleFor(x => x.Request.Debit).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.Credit).GreaterThanOrEqualTo(0);
    }
}

public sealed class AddJournalLineCommandHandler
    : IRequestHandler<AddJournalLineCommand, Result<JournalLineResponse>>
{
    private readonly IJournalEntryRepository _entries;
    private readonly IJournalLineRepository _lines;
    private readonly IGlAccountRepository _accounts;
    private readonly IUnitOfWork _uow;

    public AddJournalLineCommandHandler(IJournalEntryRepository entries,
        IJournalLineRepository lines, IGlAccountRepository accounts, IUnitOfWork uow)
    {
        _entries = entries;
        _lines = lines;
        _accounts = accounts;
        _uow = uow;
    }

    public async Task<Result<JournalLineResponse>> Handle(AddJournalLineCommand cmd,
        CancellationToken ct)
    {
        var entry = await _entries.GetByIdAsync(cmd.JournalEntryId, ct);
        if (entry is null)
        {
            return Result<JournalLineResponse>.Failure(Errors.NotFound("JournalEntry"));
        }

        if (entry.Status != Domain.JournalEntry.Draft)
        {
            return Result<JournalLineResponse>.Failure(Errors.Validation(
                "Lines can only be added to a DRAFT journal entry."));
        }

        var account = await _accounts.GetByIdAsync(cmd.Request.GlAccountId, ct);
        if (account is null)
        {
            return Result<JournalLineResponse>.Failure(Errors.NotFound("GlAccount"));
        }

        if (account.Status != Domain.GlAccount.Active)
        {
            return Result<JournalLineResponse>.Failure(Errors.Validation(
                "An INACTIVE GL account cannot take new journal lines."));
        }

        var created = Domain.JournalLine.Create(cmd.JournalEntryId, cmd.Request.GlAccountId,
            cmd.Request.Debit, cmd.Request.Credit);
        if (created.IsFailure)
        {
            return Result<JournalLineResponse>.Failure(created.Error!);
        }

        var line = created.Value!;
        _lines.Add(line);
        await _uow.SaveChangesAsync(ct);
        return Result<JournalLineResponse>.Success(JournalLineResponse.From(line));
    }
}
