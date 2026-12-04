using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Finance.Application.Commands.JournalEntries;

/// <summary>
/// Creates a DRAFT journal entry. EntryNumber is unique per tenant and
/// IdempotencyKey is unique — a duplicate number returns 409, and a
/// repeated idempotency key returns the original entry instead of creating
/// a second one. No outbox event: a DRAFT entry is internal until it is
/// posted. Lines are added afterwards (AddJournalLine) — an entry with no
/// lines cannot post.
/// </summary>
public sealed record CreateJournalEntryCommand(CreateJournalEntryRequest Request)
    : ICommand<JournalEntryResponse>;

public sealed class CreateJournalEntryCommandValidator
    : AbstractValidator<CreateJournalEntryCommand>
{
    public CreateJournalEntryCommandValidator()
    {
        RuleFor(x => x.Request.EntryNumber).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.EntryDate).NotEqual(default(DateOnly));
        RuleFor(x => x.Request.SourceType).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.SourceId).NotEmpty();
        RuleFor(x => x.Request.Narration).MaximumLength(500)
            .When(x => x.Request.Narration is not null);
        RuleFor(x => x.Request.IdempotencyKey).NotEmpty().MaximumLength(128)
            .When(x => x.Request.IdempotencyKey is not null);
    }
}

public sealed class CreateJournalEntryCommandHandler
    : IRequestHandler<CreateJournalEntryCommand, Result<JournalEntryResponse>>
{
    private readonly IJournalEntryRepository _entries;
    private readonly IUnitOfWork _uow;

    public CreateJournalEntryCommandHandler(IJournalEntryRepository entries, IUnitOfWork uow)
    {
        _entries = entries;
        _uow = uow;
    }

    public async Task<Result<JournalEntryResponse>> Handle(CreateJournalEntryCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _entries.ExistsAsync(e => e.EntryNumber == request.EntryNumber, ct))
        {
            return Result<JournalEntryResponse>.Failure(Errors.Conflict(
                $"Journal entry {request.EntryNumber} already exists."));
        }

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await _entries.ListAsync(
                e => e.IdempotencyKey == request.IdempotencyKey,
                new PaginationParams(1, 1), ct);
            if (existing.Total > 0)
            {
                return Result<JournalEntryResponse>.SuccessReplay(
                    JournalEntryResponse.From(existing.Items[0]));
            }
        }

        var created = Domain.JournalEntry.Create(request.EntryNumber, request.EntryDate,
            request.SourceType, request.SourceId, request.Narration,
            request.IdempotencyKey);
        if (created.IsFailure)
        {
            return Result<JournalEntryResponse>.Failure(created.Error!);
        }

        var entry = created.Value!;
        _entries.Add(entry);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<JournalEntryResponse>.Failure(Errors.Conflict(
                $"Journal entry {request.EntryNumber} already exists."));
        }

        return Result<JournalEntryResponse>.Success(JournalEntryResponse.From(entry));
    }
}
