using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Slice 10 Part B (S-E13.5) till customer linking. Pre-completion
/// (DRAFT/HELD, pos.sell): attach / change / clear to walk-in freely.
/// After completion (COMPLETED/RETURNED, pos.customer.attach — checked
/// by the controller and re-checked here against the actor): only a
/// walk-in sale gains a customer, audited, and PosSaleCustomerAttached
/// lets Customer earn retroactively exactly once. A sale carrying a
/// CREDIT/POINTS/COUPON tender cannot change or lose its customer —
/// those tenders are bound to that customer (remove the tender first).
/// Customer existence/activity is Customer's truth: the till resolves
/// the customer through Customer lookup/quick-create before attaching;
/// POS stores the id + phone snapshot only (no cross-service FK/read).
/// </summary>
public sealed record AttachCustomerCommand(Guid SaleId,
    AttachCustomerRequest Request, bool AfterCompletion = false,
    PosActor? Actor = null) : ICommand<SaleResponse>;

public sealed class AttachCustomerCommandValidator
    : AbstractValidator<AttachCustomerCommand>
{
    public AttachCustomerCommandValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
        RuleFor(x => x.Request.CustomerId).NotEmpty()
            .When(x => x.Request.CustomerId.HasValue);
        RuleFor(x => x.Request.CustomerPhone).MaximumLength(20);
    }
}

public sealed class AttachCustomerCommandHandler
    : IRequestHandler<AttachCustomerCommand, Result<SaleResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly ISalePaymentRepository _payments;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter? _outbox;
    private readonly ITenantProvider? _tenant;
    private readonly IPosAuditLogRepository? _audit;

    public AttachCustomerCommandHandler(ISaleRepository sales,
        ISaleLineRepository lines, ISalePaymentRepository payments,
        IUnitOfWork uow, IOutboxWriter? outbox = null,
        ITenantProvider? tenant = null, IPosAuditLogRepository? audit = null)
    {
        _sales = sales; _lines = lines; _payments = payments; _uow = uow;
        _outbox = outbox; _tenant = tenant; _audit = audit;
    }

    public async Task<Result<SaleResponse>> Handle(AttachCustomerCommand cmd,
        CancellationToken ct)
    {
        var actorResult = PosActor.Require(cmd.Actor);
        if (actorResult.IsFailure)
            return Result<SaleResponse>.Failure(actorResult.Error!);
        var actor = actorResult.Value!;

        if (cmd.AfterCompletion && !actor.Has("pos.customer.attach"))
            return Result<SaleResponse>.Failure(Errors.Forbidden(
                "Attaching a customer after the sale needs the " +
                "pos.customer.attach permission."));

        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
            return Result<SaleResponse>.Failure(Errors.NotFound("Sale"));

        var scope = actor.RequireStore(sale.StoreId);
        if (scope.IsFailure)
            return Result<SaleResponse>.Failure(scope.Error!);

        var previousCustomerId = sale.CustomerId;
        var changing = previousCustomerId != cmd.Request.CustomerId;
        if (changing && sale.Status is Domain.Sale.Draft or Domain.Sale.Held)
        {
            var payments = await ListPaymentsAsync(cmd.SaleId, ct);
            var bound = payments.FirstOrDefault(p =>
                Domain.SalePayment.RequiresCustomer(p.Method)
                && Domain.SalePayment.CountsTowardTotal(p.Status));
            if (bound is not null)
                return Result<SaleResponse>.Failure(Errors.Validation(
                    $"This sale carries a {bound.Method} tender bound to " +
                    "the attached customer — remove that tender before " +
                    "changing or clearing the customer."));
        }

        var attached = sale.AttachCustomer(cmd.Request.CustomerId,
            cmd.Request.CustomerPhone, cmd.AfterCompletion);
        if (attached.IsFailure)
            return Result<SaleResponse>.Failure(attached.Error!);

        if (changing && _audit is not null)
        {
            var action = cmd.AfterCompletion
                ? Domain.PosAuditLog.CustomerAttachedAfterSale
                : cmd.Request.CustomerId.HasValue
                    ? Domain.PosAuditLog.CustomerAttached
                    : Domain.PosAuditLog.CustomerDetached;
            // Ids + masked phone only in the audit detail (privacy).
            var phone = cmd.Request.CustomerPhone;
            var masked = string.IsNullOrWhiteSpace(phone) || phone.Length < 4
                ? null : $"phone=******{phone[^4..]}";
            _audit.Add(Domain.PosAuditLog.Create(sale.StoreId, sale.TillId,
                actor.UserId, null, action, "Sale", sale.Id, null,
                $"from={previousCustomerId?.ToString() ?? "walk-in"} " +
                $"to={cmd.Request.CustomerId?.ToString() ?? "walk-in"}" +
                (masked is null ? string.Empty : $" {masked}")).Value!);
        }

        if (cmd.AfterCompletion && changing && !sale.IsTraining
            && _outbox is not null && _tenant is not null)
        {
            var lines = await ListLinesAsync(cmd.SaleId, ct);
            await _outbox.AddAsync("Sale", sale.Id,
                nameof(PosSaleCustomerAttached),
                new PosSaleCustomerAttached(_tenant.TenantId, sale.Id,
                    sale.InvoiceNumber, sale.StoreId, sale.TillId,
                    sale.GrandTotal,
                    lines.Select(l => new PosSaleLineItem(l.SkuId, l.BaseQty,
                        l.BatchId, l.LineTotal)).ToList(),
                    DateTimeOffset.UtcNow, cmd.Request.CustomerId!.Value,
                    sale.TaxTotal), ct);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SaleResponse>.Success(SaleResponse.From(sale));
    }

    private async Task<List<Domain.SalePayment>> ListPaymentsAsync(Guid saleId,
        CancellationToken ct)
    {
        var all = new List<Domain.SalePayment>();
        for (var page = 1; ; page++)
        {
            var batch = await _payments.ListAsync(p => p.SaleId == saleId,
                new PaginationParams(page, 100), ct);
            all.AddRange(batch.Items);
            if (batch.Items.Count < 100) break;
        }
        return all;
    }

    private async Task<List<Domain.SaleLine>> ListLinesAsync(Guid saleId,
        CancellationToken ct)
    {
        var all = new List<Domain.SaleLine>();
        for (var page = 1; ; page++)
        {
            var batch = await _lines.ListAsync(l => l.SaleId == saleId,
                new PaginationParams(page, 100), ct);
            all.AddRange(batch.Items);
            if (batch.Items.Count < 100) break;
        }
        return all;
    }
}
