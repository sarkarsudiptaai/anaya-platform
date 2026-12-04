using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.OfflineSync;

/// <summary>
/// Returns a FAILED entry to QUEUED for another sync attempt. A CONFLICT
/// entry can be retried only once its conflict is resolved — if an OPEN
/// conflict still exists for the same document, the retry is rejected with
/// 400 and the person must resolve the conflict first.
/// </summary>
public sealed record RetryOfflineSyncCommand(Guid QueueId)
    : ICommand<OfflineSyncQueueResponse>;

public sealed class RetryOfflineSyncCommandValidator
    : AbstractValidator<RetryOfflineSyncCommand>
{
    public RetryOfflineSyncCommandValidator()
    {
        RuleFor(x => x.QueueId).NotEmpty();
    }
}

public sealed class RetryOfflineSyncCommandHandler
    : IRequestHandler<RetryOfflineSyncCommand, Result<OfflineSyncQueueResponse>>
{
    private readonly IOfflineSyncQueueRepository _queue;
    private readonly ISyncConflictRepository _conflicts;
    private readonly IUnitOfWork _uow;

    public RetryOfflineSyncCommandHandler(IOfflineSyncQueueRepository queue,
        ISyncConflictRepository conflicts, IUnitOfWork uow)
    {
        _queue = queue;
        _conflicts = conflicts;
        _uow = uow;
    }

    public async Task<Result<OfflineSyncQueueResponse>> Handle(
        RetryOfflineSyncCommand cmd, CancellationToken ct)
    {
        var entry = await _queue.GetByIdAsync(cmd.QueueId, ct);
        if (entry is null)
        {
            return Result<OfflineSyncQueueResponse>.Failure(Errors.NotFound("OfflineSyncQueue"));
        }

        if (entry.Status == Domain.OfflineSyncQueue.Failed)
        {
            var retried = entry.Retry();
            if (retried.IsFailure)
            {
                return Result<OfflineSyncQueueResponse>.Failure(retried.Error!);
            }
        }
        else if (entry.Status == Domain.OfflineSyncQueue.Conflict)
        {
            if (await _conflicts.ExistsAsync(c => c.DocumentType == entry.DocumentType
                && c.DocumentId == entry.DocumentId
                && c.Status == Domain.SyncConflict.Open, ct))
            {
                return Result<OfflineSyncQueueResponse>.Failure(Errors.Validation(
                    "The conflict for this document is still OPEN — resolve it before retrying the sync."));
            }

            var retried = entry.RetryAfterConflictResolved();
            if (retried.IsFailure)
            {
                return Result<OfflineSyncQueueResponse>.Failure(retried.Error!);
            }
        }
        else
        {
            return Result<OfflineSyncQueueResponse>.Failure(Errors.Validation(
                $"Only a FAILED or CONFLICT entry can be retried (current status: {entry.Status})."));
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OfflineSyncQueueResponse>.Success(OfflineSyncQueueResponse.From(entry));
    }
}
