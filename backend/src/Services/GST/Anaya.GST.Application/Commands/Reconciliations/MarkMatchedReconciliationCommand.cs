using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.Reconciliations;

/// <summary>
/// Records a clean reconciliation run (OPEN → MATCHED, no difference).
/// Emits <c>ReconciliationMatched</c>.
/// </summary>
public sealed record MarkMatchedReconciliationCommand(Guid ReconciliationId)
    : ICommand<ReconciliationResponse>;

public sealed class MarkMatchedReconciliationCommandValidator
    : AbstractValidator<MarkMatchedReconciliationCommand>
{
    public MarkMatchedReconciliationCommandValidator()
    {
        RuleFor(x => x.ReconciliationId).NotEmpty();
    }
}

public sealed class MarkMatchedReconciliationCommandHandler
    : IRequestHandler<MarkMatchedReconciliationCommand, Result<ReconciliationResponse>>
{
    private readonly IReconciliationRepository _reconciliations;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkMatchedReconciliationCommandHandler(
        IReconciliationRepository reconciliations, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _reconciliations = reconciliations;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReconciliationResponse>> Handle(
        MarkMatchedReconciliationCommand cmd, CancellationToken ct)
    {
        var reconciliation = await _reconciliations.GetByIdAsync(
            cmd.ReconciliationId, ct);
        if (reconciliation is null)
        {
            return Result<ReconciliationResponse>.Failure(Errors.NotFound("Reconciliation"));
        }

        var matched = reconciliation.MarkMatched();
        if (matched.IsFailure)
        {
            return Result<ReconciliationResponse>.Failure(matched.Error!);
        }

        await _outbox.AddAsync("Reconciliation", reconciliation.Id,
            nameof(ReconciliationMatched),
            new ReconciliationMatched(_tenant.TenantId, reconciliation.Id,
                reconciliation.ReconType, reconciliation.Period, null,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReconciliationResponse>.Success(
            ReconciliationResponse.From(reconciliation));
    }
}
