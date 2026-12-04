using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.OfflineSync;

/// <summary>
/// Marks a QUEUED entry SYNCED — the document reached head office.
/// Emits <c>PosOfflineSyncCompleted</c>.
/// </summary>
public sealed record MarkOfflineSyncSyncedCommand(Guid QueueId)
    : ICommand<OfflineSyncQueueResponse>;

public sealed class MarkOfflineSyncSyncedCommandValidator
    : AbstractValidator<MarkOfflineSyncSyncedCommand>
{
    public MarkOfflineSyncSyncedCommandValidator()
    {
        RuleFor(x => x.QueueId).NotEmpty();
    }
}

public sealed class MarkOfflineSyncSyncedCommandHandler
    : IRequestHandler<MarkOfflineSyncSyncedCommand, Result<OfflineSyncQueueResponse>>
{
    private readonly IOfflineSyncQueueRepository _queue;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkOfflineSyncSyncedCommandHandler(IOfflineSyncQueueRepository queue,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _queue = queue;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<OfflineSyncQueueResponse>> Handle(
        MarkOfflineSyncSyncedCommand cmd, CancellationToken ct)
    {
        var entry = await _queue.GetByIdAsync(cmd.QueueId, ct);
        if (entry is null)
        {
            return Result<OfflineSyncQueueResponse>.Failure(Errors.NotFound("OfflineSyncQueue"));
        }

        var synced = entry.MarkSynced();
        if (synced.IsFailure)
        {
            return Result<OfflineSyncQueueResponse>.Failure(synced.Error!);
        }

        await _outbox.AddAsync("OfflineSyncQueue", entry.Id,
            nameof(PosOfflineSyncCompleted),
            new PosOfflineSyncCompleted(_tenant.TenantId, entry.Id, entry.DocumentType,
                entry.DocumentId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<OfflineSyncQueueResponse>.Success(OfflineSyncQueueResponse.From(entry));
    }
}
