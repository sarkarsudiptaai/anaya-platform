using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.Reconciliations;

/// <summary>
/// Deletes an OPEN reconciliation run. A MATCHED or DIFFERENCE run is a
/// completed record and is never deleted — 409.
/// </summary>
public sealed record DeleteReconciliationCommand(Guid ReconciliationId) : ICommand;

public sealed class DeleteReconciliationCommandValidator
    : AbstractValidator<DeleteReconciliationCommand>
{
    public DeleteReconciliationCommandValidator()
    {
        RuleFor(x => x.ReconciliationId).NotEmpty();
    }
}

public sealed class DeleteReconciliationCommandHandler
    : IRequestHandler<DeleteReconciliationCommand, Result>
{
    private readonly IReconciliationRepository _reconciliations;
    private readonly IUnitOfWork _uow;

    public DeleteReconciliationCommandHandler(
        IReconciliationRepository reconciliations, IUnitOfWork uow)
    {
        _reconciliations = reconciliations;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteReconciliationCommand cmd,
        CancellationToken ct)
    {
        var reconciliation = await _reconciliations.GetByIdAsync(
            cmd.ReconciliationId, ct);
        if (reconciliation is null)
        {
            return Result.Failure(Errors.NotFound("Reconciliation"));
        }

        if (reconciliation.Status != Domain.Reconciliation.Open)
        {
            return Result.Failure(Errors.Conflict(
                "Only an OPEN reconciliation can be deleted."));
        }

        _reconciliations.Remove(reconciliation);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
