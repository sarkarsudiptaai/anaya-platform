using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.Reconciliations;

/// <summary>
/// Resolves a reconciliation that had a difference (DIFFERENCE →
/// MATCHED). A person decides — the resolver's id travels in the command
/// (from the JWT sub claim, the Procurement approver/resolver pattern)
/// and is recorded in <c>ResolvedBy</c>. Emits
/// <c>ReconciliationMatched</c> with the resolver.
/// </summary>
public sealed record ResolveReconciliationCommand(Guid ReconciliationId, Guid ResolvedBy)
    : ICommand<ReconciliationResponse>;

public sealed class ResolveReconciliationCommandValidator
    : AbstractValidator<ResolveReconciliationCommand>
{
    public ResolveReconciliationCommandValidator()
    {
        RuleFor(x => x.ReconciliationId).NotEmpty();
        RuleFor(x => x.ResolvedBy).NotEmpty();
    }
}

public sealed class ResolveReconciliationCommandHandler
    : IRequestHandler<ResolveReconciliationCommand, Result<ReconciliationResponse>>
{
    private readonly IReconciliationRepository _reconciliations;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ResolveReconciliationCommandHandler(
        IReconciliationRepository reconciliations, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _reconciliations = reconciliations;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReconciliationResponse>> Handle(
        ResolveReconciliationCommand cmd, CancellationToken ct)
    {
        var reconciliation = await _reconciliations.GetByIdAsync(
            cmd.ReconciliationId, ct);
        if (reconciliation is null)
        {
            return Result<ReconciliationResponse>.Failure(Errors.NotFound("Reconciliation"));
        }

        var resolved = reconciliation.Resolve(cmd.ResolvedBy);
        if (resolved.IsFailure)
        {
            return Result<ReconciliationResponse>.Failure(resolved.Error!);
        }

        await _outbox.AddAsync("Reconciliation", reconciliation.Id,
            nameof(ReconciliationMatched),
            new ReconciliationMatched(_tenant.TenantId, reconciliation.Id,
                reconciliation.ReconType, reconciliation.Period,
                reconciliation.ResolvedBy, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReconciliationResponse>.Success(
            ReconciliationResponse.From(reconciliation));
    }
}
