using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.OfflineSync;

/// <summary>
/// Marks a QUEUED entry FAILED after a sync attempt, recording the error
/// and counting the attempt. A FAILED entry can be retried back to QUEUED.
/// </summary>
public sealed record MarkOfflineSyncFailedCommand(Guid QueueId,
    MarkOfflineSyncFailedRequest Request) : ICommand<OfflineSyncQueueResponse>;

public sealed class MarkOfflineSyncFailedCommandValidator
    : AbstractValidator<MarkOfflineSyncFailedCommand>
{
    public MarkOfflineSyncFailedCommandValidator()
    {
        RuleFor(x => x.QueueId).NotEmpty();
    }
}

public sealed class MarkOfflineSyncFailedCommandHandler
    : IRequestHandler<MarkOfflineSyncFailedCommand, Result<OfflineSyncQueueResponse>>
{
    private readonly IOfflineSyncQueueRepository _queue;
    private readonly IUnitOfWork _uow;

    public MarkOfflineSyncFailedCommandHandler(IOfflineSyncQueueRepository queue,
        IUnitOfWork uow)
    {
        _queue = queue;
        _uow = uow;
    }

    public async Task<Result<OfflineSyncQueueResponse>> Handle(
        MarkOfflineSyncFailedCommand cmd, CancellationToken ct)
    {
        var entry = await _queue.GetByIdAsync(cmd.QueueId, ct);
        if (entry is null)
        {
            return Result<OfflineSyncQueueResponse>.Failure(Errors.NotFound("OfflineSyncQueue"));
        }

        var failed = entry.MarkFailed(cmd.Request.LastError);
        if (failed.IsFailure)
        {
            return Result<OfflineSyncQueueResponse>.Failure(failed.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<OfflineSyncQueueResponse>.Success(OfflineSyncQueueResponse.From(entry));
    }
}
