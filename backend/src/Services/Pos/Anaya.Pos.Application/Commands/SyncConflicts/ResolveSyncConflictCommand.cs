using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.SyncConflicts;

/// <summary>
/// Resolves an OPEN conflict with a person's decision, recorded as free text
/// (e.g. "SERVER_WINS" or "LOCAL_WINS" with the reason) plus who decided.
/// Resolving does not re-queue the document — the operator retries the queue
/// entry afterwards (a CONFLICT entry retries only once no OPEN conflict
/// remains for its document).
/// </summary>
public sealed record ResolveSyncConflictCommand(Guid ConflictId,
    ResolveSyncConflictRequest Request, PosActor? Actor = null)
    : ICommand<SyncConflictResponse>;

public sealed class ResolveSyncConflictCommandValidator
    : AbstractValidator<ResolveSyncConflictCommand>
{
    public ResolveSyncConflictCommandValidator()
    {
        RuleFor(x => x.ConflictId).NotEmpty();
        RuleFor(x => x.Request.Resolution).NotEmpty().MaximumLength(500);
    }
}

public sealed class ResolveSyncConflictCommandHandler
    : IRequestHandler<ResolveSyncConflictCommand, Result<SyncConflictResponse>>
{
    private readonly ISyncConflictRepository _conflicts;
    private readonly IUnitOfWork _uow;
    private readonly IPosAuditLogRepository? _audit;

    public ResolveSyncConflictCommandHandler(ISyncConflictRepository conflicts,
        IUnitOfWork uow, IPosAuditLogRepository? audit = null)
    {
        _conflicts = conflicts;
        _uow = uow;
        _audit = audit;
    }

    public async Task<Result<SyncConflictResponse>> Handle(ResolveSyncConflictCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
        {
            return Result<SyncConflictResponse>.Failure(actorResult.Error!);
        }

        var conflict = await _conflicts.GetByIdAsync(cmd.ConflictId, ct);
        if (conflict is null)
        {
            return Result<SyncConflictResponse>.Failure(Errors.NotFound("SyncConflict"));
        }

        var resolved = conflict.Resolve(actorResult.Value!.UserId, cmd.Request.Resolution);
        if (resolved.IsFailure)
        {
            return Result<SyncConflictResponse>.Failure(resolved.Error!);
        }

        _audit?.Add(Domain.PosAuditLog.Create(null, null, actorResult.Value.UserId, null,
            Domain.PosAuditLog.SyncConflictResolved, "SyncConflict", conflict.Id,
            cmd.Request.Resolution, $"document={conflict.DocumentType}:{conflict.DocumentId}").Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<SyncConflictResponse>.Success(SyncConflictResponse.From(conflict));
    }
}
