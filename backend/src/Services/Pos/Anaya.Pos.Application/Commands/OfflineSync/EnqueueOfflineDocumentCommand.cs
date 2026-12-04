using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.OfflineSync;

/// <summary>
/// Queues an offline-created document for sync to head office. A document
/// that already has a QUEUED entry returns 409 — the same document must not
/// wait twice. No outbox event: this queue IS the offline mechanism; the
/// event fires when the entry actually syncs.
/// </summary>
public sealed record EnqueueOfflineDocumentCommand(EnqueueOfflineDocumentRequest Request)
    : ICommand<OfflineSyncQueueResponse>;

public sealed class EnqueueOfflineDocumentCommandValidator
    : AbstractValidator<EnqueueOfflineDocumentCommand>
{
    public EnqueueOfflineDocumentCommandValidator()
    {
        RuleFor(x => x.Request.DocumentType).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Request.DocumentId).NotEmpty();
        RuleFor(x => x.Request.Payload).NotEmpty();
    }
}

public sealed class EnqueueOfflineDocumentCommandHandler
    : IRequestHandler<EnqueueOfflineDocumentCommand, Result<OfflineSyncQueueResponse>>
{
    private readonly IOfflineSyncQueueRepository _queue;
    private readonly IUnitOfWork _uow;

    public EnqueueOfflineDocumentCommandHandler(IOfflineSyncQueueRepository queue,
        IUnitOfWork uow)
    {
        _queue = queue;
        _uow = uow;
    }

    public async Task<Result<OfflineSyncQueueResponse>> Handle(
        EnqueueOfflineDocumentCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _queue.ExistsAsync(q => q.DocumentType == request.DocumentType
            && q.DocumentId == request.DocumentId
            && q.Status == Domain.OfflineSyncQueue.Queued, ct))
        {
            return Result<OfflineSyncQueueResponse>.Failure(Errors.Conflict(
                $"Document {request.DocumentType}/{request.DocumentId} is already queued for sync."));
        }

        var created = Domain.OfflineSyncQueue.Create(request.DocumentType,
            request.DocumentId, request.Payload);
        if (created.IsFailure)
        {
            return Result<OfflineSyncQueueResponse>.Failure(created.Error!);
        }

        var entry = created.Value!;
        _queue.Add(entry);
        await _uow.SaveChangesAsync(ct);
        return Result<OfflineSyncQueueResponse>.Success(OfflineSyncQueueResponse.From(entry));
    }
}
