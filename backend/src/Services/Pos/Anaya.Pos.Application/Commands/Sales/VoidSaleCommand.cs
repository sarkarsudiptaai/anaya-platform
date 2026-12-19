using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Voids a COMPLETED sale. The Void record (reason, who voided it, who
/// approved it) and the sale's move to VOIDED commit in one transaction, with
/// the <c>PosSaleVoided</c> outbox event carrying the lines so Inventory can
/// put the stock back without a follow-up read. A voided sale cannot be
/// voided again — the status check rejects it — and a person cannot approve
/// their own void (A02 void/discount abuse control).
/// </summary>
public sealed record VoidSaleCommand(Guid SaleId, VoidSaleRequest Request,
    PosActor? Actor = null, PosActor? Approver = null)
    : ICommand<VoidResponse>;

public sealed class VoidSaleCommandValidator : AbstractValidator<VoidSaleCommand>
{
    public VoidSaleCommandValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
        RuleFor(x => x.Request.ReasonCode).NotEmpty().MaximumLength(64);
    }
}

public sealed class VoidSaleCommandHandler
    : IRequestHandler<VoidSaleCommand, Result<VoidResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly IVoidRepository _voids;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IPosAuditLogRepository? _audit;

    public VoidSaleCommandHandler(ISaleRepository sales, ISaleLineRepository lines,
        IVoidRepository voids, IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant,
        IPosAuditLogRepository? audit = null)
    {
        _sales = sales;
        _lines = lines;
        _voids = voids;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _audit = audit;
    }

    public async Task<Result<VoidResponse>> Handle(VoidSaleCommand cmd, CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
        {
            return Result<VoidResponse>.Failure(actorResult.Error!);
        }

        var actor = actorResult.Value!;
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
        {
            return Result<VoidResponse>.Failure(Errors.NotFound("Sale"));
        }

        if (sale.Status != Domain.Sale.Completed)
        {
            return Result<VoidResponse>.Failure(Errors.Validation(
                $"Only a COMPLETED sale can be voided (current status: {sale.Status})."));
        }

        var scope = actor.RequireStore(sale.StoreId);
        if (scope.IsFailure)
        {
            return Result<VoidResponse>.Failure(scope.Error!);
        }

        // Approver authenticated with their own token (S-E2.1), holding
        // pos.void.approve, different person — self-void is impossible with
        // real identities, and a forged GUID in the body no longer exists.
        var approverResult = PosActor.RequireApprover(actor, cmd.Approver,
            "pos.void.approve", sale.StoreId);
        if (approverResult.IsFailure)
        {
            return Result<VoidResponse>.Failure(approverResult.Error!);
        }

        var request = cmd.Request;
        var created = Domain.Void.Create(cmd.SaleId, request.ReasonCode, actor.UserId,
            approverResult.Value!.UserId);
        if (created.IsFailure)
        {
            return Result<VoidResponse>.Failure(created.Error!);
        }

        var voided = sale.Void();
        if (voided.IsFailure)
        {
            return Result<VoidResponse>.Failure(voided.Error!);
        }

        var voidRecord = created.Value!;
        _voids.Add(voidRecord);
        _audit?.Add(Domain.PosAuditLog.Create(sale.StoreId, sale.TillId, actor.UserId,
            approverResult.Value.UserId, Domain.PosAuditLog.SaleVoided, "Sale", sale.Id,
            request.ReasonCode, $"invoice={sale.InvoiceNumber} total={sale.GrandTotal}").Value!);

        var lines = await ListLinesAsync(cmd.SaleId, ct);
        await _outbox.AddAsync("Sale", sale.Id, nameof(PosSaleVoided),
            new PosSaleVoided(_tenant.TenantId, sale.Id, sale.InvoiceNumber,
                sale.StoreId, sale.GrandTotal,
                lines.Select(l => new PosSaleLineItem(l.SkuId, l.Qty, l.BatchId)).ToList(),
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<VoidResponse>.Success(VoidResponse.From(voidRecord));
    }

    private async Task<List<Domain.SaleLine>> ListLinesAsync(Guid saleId,
        CancellationToken ct)
    {
        var lines = new List<Domain.SaleLine>();
        var page = 1;
        while (true)
        {
            var batch = await _lines.ListAsync(l => l.SaleId == saleId,
                new PaginationParams(page, 100), ct);
            lines.AddRange(batch.Items);
            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return lines;
    }
}
