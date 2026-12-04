using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.RawMaterialIssues;

/// <summary>
/// Issues raw material from stock to a work order. The raw SKU must be on the
/// order's BOM, and the cumulative issued quantity can never exceed the BOM
/// requirement — qty_per_unit × qty_planned × (1 + scrap%). The first issue
/// against a RELEASED order starts it (RELEASED → IN_PROGRESS). Outbox
/// <c>ProductionRawMaterialIssued</c> so Inventory decrements raw stock.
/// </summary>
public sealed record IssueRawMaterialCommand(IssueRawMaterialRequest Request) : ICommand<RawMaterialIssueResponse>;

public sealed class IssueRawMaterialCommandValidator : AbstractValidator<IssueRawMaterialCommand>
{
    public IssueRawMaterialCommandValidator()
    {
        RuleFor(x => x.Request.WoId).NotEmpty();
        RuleFor(x => x.Request.RawSkuId).NotEmpty();
        RuleFor(x => x.Request.QtyIssued).GreaterThan(0);
    }
}

public sealed class IssueRawMaterialCommandHandler : IRequestHandler<IssueRawMaterialCommand, Result<RawMaterialIssueResponse>>
{
    private readonly IRawMaterialIssueRepository _issues;
    private readonly IWorkOrderRepository _workOrders;
    private readonly IBomLineRepository _bomLines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public IssueRawMaterialCommandHandler(IRawMaterialIssueRepository issues,
        IWorkOrderRepository workOrders, IBomLineRepository bomLines,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _issues = issues;
        _workOrders = workOrders;
        _bomLines = bomLines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<RawMaterialIssueResponse>> Handle(IssueRawMaterialCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var workOrder = await _workOrders.GetByIdAsync(request.WoId, ct);
        if (workOrder is null)
        {
            return Result<RawMaterialIssueResponse>.Failure(Errors.Validation("Work order does not exist."));
        }

        if (workOrder.Status is not (Domain.WorkOrder.Released or Domain.WorkOrder.InProgress))
        {
            return Result<RawMaterialIssueResponse>.Failure(Errors.Validation(
                $"Raw material can only be issued against a RELEASED or IN_PROGRESS work order (current status: {workOrder.Status})."));
        }

        // The raw SKU must be on the order's BOM, and the cumulative issue is
        // capped at the BOM requirement (scrap allowance included).
        var bomLines = await _bomLines.ListAsync(l => l.BomId == workOrder.BomId
            && l.RawSkuId == request.RawSkuId, new PaginationParams(1, 500), ct);
        if (bomLines.Items.Count == 0)
        {
            return Result<RawMaterialIssueResponse>.Failure(Errors.Validation(
                "Raw SKU is not on the work order's BOM."));
        }

        var required = bomLines.Items.Sum(l => l.QtyPerUnit * workOrder.QtyPlanned
            * (1 + (l.ScrapPct ?? 0) / 100m));
        var alreadyIssued = await _issues.ListAsync(i => i.WoId == workOrder.Id
            && i.RawSkuId == request.RawSkuId, new PaginationParams(1, 500), ct);
        var issuedSoFar = alreadyIssued.Items.Sum(i => i.QtyIssued);
        if (issuedSoFar + request.QtyIssued > required)
        {
            return Result<RawMaterialIssueResponse>.Failure(Errors.Validation(
                $"Issuing {request.QtyIssued} would exceed the BOM requirement of {required} for this raw SKU ({issuedSoFar} already issued)."));
        }

        var created = Domain.RawMaterialIssue.Create(request.WoId, request.RawSkuId,
            request.QtyIssued, request.IssuedBy);
        if (created.IsFailure)
        {
            return Result<RawMaterialIssueResponse>.Failure(created.Error!);
        }

        var issue = created.Value!;

        // First issue starts production.
        if (workOrder.Status == Domain.WorkOrder.Released)
        {
            var started = workOrder.Start();
            if (started.IsFailure)
            {
                return Result<RawMaterialIssueResponse>.Failure(started.Error!);
            }
        }

        _issues.Add(issue);

        await _outbox.AddAsync("RawMaterialIssue", issue.Id, nameof(ProductionRawMaterialIssued),
            new ProductionRawMaterialIssued(_tenant.TenantId, issue.Id, issue.WoId,
                workOrder.StoreId, issue.RawSkuId, issue.QtyIssued, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<RawMaterialIssueResponse>.Success(RawMaterialIssueResponse.From(issue));
    }
}
