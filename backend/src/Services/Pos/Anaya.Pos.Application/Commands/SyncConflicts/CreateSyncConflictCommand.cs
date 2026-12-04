using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.SyncConflicts;

/// <summary>
/// Opens a sync conflict directly — for a disagreement discovered outside
/// the queue flow (for example a master-data sync). Conflicts raised from a
/// queue entry come through MarkOfflineSyncConflict instead. Emits
/// <c>PosSyncConflictRaised</c>.
/// </summary>
public sealed record CreateSyncConflictCommand(CreateSyncConflictRequest Request)
    : ICommand<SyncConflictResponse>;

public sealed class CreateSyncConflictCommandValidator
    : AbstractValidator<CreateSyncConflictCommand>
{
    public CreateSyncConflictCommandValidator()
    {
        RuleFor(x => x.Request.DocumentType).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Request.DocumentId).NotEmpty();
    }
}

public sealed class CreateSyncConflictCommandHandler
    : IRequestHandler<CreateSyncConflictCommand, Result<SyncConflictResponse>>
{
    private readonly ISyncConflictRepository _conflicts;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateSyncConflictCommandHandler(ISyncConflictRepository conflicts,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _conflicts = conflicts;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<SyncConflictResponse>> Handle(CreateSyncConflictCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.SyncConflict.Create(request.DocumentType, request.DocumentId,
            request.LocalPayload, request.ServerPayload);
        if (created.IsFailure)
        {
            return Result<SyncConflictResponse>.Failure(created.Error!);
        }

        var conflict = created.Value!;
        _conflicts.Add(conflict);

        await _outbox.AddAsync("SyncConflict", conflict.Id, nameof(PosSyncConflictRaised),
            new PosSyncConflictRaised(_tenant.TenantId, conflict.Id, conflict.DocumentType,
                conflict.DocumentId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<SyncConflictResponse>.Success(SyncConflictResponse.From(conflict));
    }
}
