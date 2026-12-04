using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.GST.Application.Commands.Reconciliations;

/// <summary>
/// Starts a reconciliation run for a period (BANK, GST or STOCK). One
/// run per (type, period) per tenant is the working convention — a
/// duplicate returns 409. The run itself records the outcome; no matching
/// algorithm is invented (the DDL gives the run no line items). Emits
/// <c>ReconciliationCreated</c>.
/// </summary>
public sealed record CreateReconciliationCommand(CreateReconciliationRequest Request)
    : ICommand<ReconciliationResponse>;

public sealed class CreateReconciliationCommandValidator
    : AbstractValidator<CreateReconciliationCommand>
{
    public CreateReconciliationCommandValidator()
    {
        RuleFor(x => x.Request.ReconType).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.Period).NotEmpty().MaximumLength(32);
    }
}

public sealed class CreateReconciliationCommandHandler
    : IRequestHandler<CreateReconciliationCommand, Result<ReconciliationResponse>>
{
    private readonly IReconciliationRepository _reconciliations;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateReconciliationCommandHandler(
        IReconciliationRepository reconciliations, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _reconciliations = reconciliations;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReconciliationResponse>> Handle(
        CreateReconciliationCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _reconciliations.ExistsAsync(r => r.ReconType == request.ReconType
            && r.Period == request.Period, ct))
        {
            return Result<ReconciliationResponse>.Failure(Errors.Conflict(
                $"Reconciliation {request.ReconType} for {request.Period} already exists."));
        }

        var created = Domain.Reconciliation.Create(request.ReconType, request.Period);
        if (created.IsFailure)
        {
            return Result<ReconciliationResponse>.Failure(created.Error!);
        }

        var reconciliation = created.Value!;
        _reconciliations.Add(reconciliation);

        await _outbox.AddAsync("Reconciliation", reconciliation.Id,
            nameof(ReconciliationCreated),
            new ReconciliationCreated(_tenant.TenantId, reconciliation.Id,
                reconciliation.ReconType, reconciliation.Period,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReconciliationResponse>.Success(
            ReconciliationResponse.From(reconciliation));
    }
}
