using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.Reconciliations;

/// <summary>
/// Records a reconciliation run with a difference (OPEN → DIFFERENCE).
/// A zero difference is a match, not a difference — 400. Emits
/// <c>ReconciliationDifferenceFound</c>.
/// </summary>
public sealed record MarkDifferenceReconciliationCommand(Guid ReconciliationId,
    MarkDifferenceRequest Request) : ICommand<ReconciliationResponse>;

public sealed class MarkDifferenceReconciliationCommandValidator
    : AbstractValidator<MarkDifferenceReconciliationCommand>
{
    public MarkDifferenceReconciliationCommandValidator()
    {
        RuleFor(x => x.ReconciliationId).NotEmpty();
        RuleFor(x => x.Request.DifferenceAmount).NotEqual(0);
    }
}

public sealed class MarkDifferenceReconciliationCommandHandler
    : IRequestHandler<MarkDifferenceReconciliationCommand, Result<ReconciliationResponse>>
{
    private readonly IReconciliationRepository _reconciliations;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkDifferenceReconciliationCommandHandler(
        IReconciliationRepository reconciliations, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _reconciliations = reconciliations;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReconciliationResponse>> Handle(
        MarkDifferenceReconciliationCommand cmd, CancellationToken ct)
    {
        var reconciliation = await _reconciliations.GetByIdAsync(
            cmd.ReconciliationId, ct);
        if (reconciliation is null)
        {
            return Result<ReconciliationResponse>.Failure(Errors.NotFound("Reconciliation"));
        }

        var differed = reconciliation.MarkDifference(cmd.Request.DifferenceAmount);
        if (differed.IsFailure)
        {
            return Result<ReconciliationResponse>.Failure(differed.Error!);
        }

        await _outbox.AddAsync("Reconciliation", reconciliation.Id,
            nameof(ReconciliationDifferenceFound),
            new ReconciliationDifferenceFound(_tenant.TenantId, reconciliation.Id,
                reconciliation.ReconType, reconciliation.Period,
                reconciliation.DifferenceAmount, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReconciliationResponse>.Success(
            ReconciliationResponse.From(reconciliation));
    }
}
