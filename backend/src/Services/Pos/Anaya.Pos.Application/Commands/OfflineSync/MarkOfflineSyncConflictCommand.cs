using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.OfflineSync;

/// <summary>
/// Marks a QUEUED entry CONFLICT — local and server copies disagree — and
/// opens the SyncConflict row that a person will resolve, in the same
/// transaction. Emits <c>PosSyncConflictRaised</c>. The entry stays CONFLICT
/// until the conflict is resolved and the entry is retried.
/// </summary>
public sealed record MarkOfflineSyncConflictCommand(Guid QueueId,
    MarkOfflineSyncConflictRequest Request) : ICommand<OfflineSyncQueueResponse>;

public sealed class MarkOfflineSyncConflictCommandValidator
    : AbstractValidator<MarkOfflineSyncConflictCommand>
{
    public MarkOfflineSyncConflictCommandValidator()
    {
        RuleFor(x => x.QueueId).NotEmpty();
    }
}

public sealed class MarkOfflineSyncConflictCommandHandler
    : IRequestHandler<MarkOfflineSyncConflictCommand, Result<OfflineSyncQueueResponse>>
{
    private readonly IOfflineSyncQueueRepository _queue;
    private readonly ISyncConflictRepository _conflicts;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkOfflineSyncConflictCommandHandler(IOfflineSyncQueueRepository queue,
        ISyncConflictRepository conflicts, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _queue = queue;
        _conflicts = conflicts;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<OfflineSyncQueueResponse>> Handle(
        MarkOfflineSyncConflictCommand cmd, CancellationToken ct)
    {
        var entry = await _queue.GetByIdAsync(cmd.QueueId, ct);
        if (entry is null)
        {
            return Result<OfflineSyncQueueResponse>.Failure(Errors.NotFound("OfflineSyncQueue"));
        }

        var conflicted = entry.MarkConflict();
        if (conflicted.IsFailure)
        {
            return Result<OfflineSyncQueueResponse>.Failure(conflicted.Error!);
        }

        var created = Domain.SyncConflict.Create(entry.DocumentType, entry.DocumentId,
            cmd.Request.LocalPayload, cmd.Request.ServerPayload);
        if (created.IsFailure)
        {
            return Result<OfflineSyncQueueResponse>.Failure(created.Error!);
        }

        var conflict = created.Value!;
        _conflicts.Add(conflict);

        await _outbox.AddAsync("SyncConflict", conflict.Id, nameof(PosSyncConflictRaised),
            new PosSyncConflictRaised(_tenant.TenantId, conflict.Id, conflict.DocumentType,
                conflict.DocumentId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<OfflineSyncQueueResponse>.Success(OfflineSyncQueueResponse.From(entry));
    }
}
