using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.CreditChecks;

/// <summary>
/// Runs the B2B credit gate (ATP-13) for a DRAFT order and records the
/// decision. The requested amount defaults to the order total. APPROVED when
/// the customer is ACTIVE and the requested amount fits inside the unused
/// credit limit, otherwise BLOCKED. A BLOCKED result holds the order — it
/// cannot be confirmed until a later check approves it. Running the check
/// again after a BLOCKED result (for example once the customer has paid) is
/// allowed while the order is still DRAFT. Emits <c>OrderCreditChecked</c>.
/// </summary>
public sealed record RunCreditCheckCommand(RunCreditCheckRequest Request)
    : ICommand<CreditCheckResponse>;

public sealed class RunCreditCheckCommandValidator : AbstractValidator<RunCreditCheckCommand>
{
    public RunCreditCheckCommandValidator()
    {
        RuleFor(x => x.Request.OrderId).NotEmpty();
        RuleFor(x => x.Request.RequestedAmount).GreaterThanOrEqualTo(0)
            .When(x => x.Request.RequestedAmount.HasValue);
    }
}

public sealed class RunCreditCheckCommandHandler
    : IRequestHandler<RunCreditCheckCommand, Result<CreditCheckResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IB2bCustomerRepository _customers;
    private readonly ICreditCheckRepository _checks;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RunCreditCheckCommandHandler(IOrderRepository orders,
        IB2bCustomerRepository customers, ICreditCheckRepository checks, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _orders = orders;
        _customers = customers;
        _checks = checks;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CreditCheckResponse>> Handle(RunCreditCheckCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var order = await _orders.GetByIdAsync(request.OrderId, ct);
        if (order is null)
        {
            return Result<CreditCheckResponse>.Failure(Errors.NotFound("Order"));
        }

        if (order.Status != Domain.Order.Draft)
        {
            return Result<CreditCheckResponse>.Failure(Errors.Validation(
                $"Credit checks run on a DRAFT order (current status: {order.Status})."));
        }

        if (!order.B2bCustomerId.HasValue)
        {
            return Result<CreditCheckResponse>.Failure(Errors.Validation(
                "Credit checks apply to B2B orders only."));
        }

        var customer = await _customers.GetByIdAsync(order.B2bCustomerId.Value, ct);
        if (customer is null)
        {
            return Result<CreditCheckResponse>.Failure(Errors.NotFound("B2bCustomer"));
        }

        var requested = request.RequestedAmount ?? order.TotalAmount;
        var result = customer.Status == Domain.B2bCustomer.Active
            && customer.CreditUsed + requested <= customer.CreditLimit
            ? Domain.CreditCheck.Approved
            : Domain.CreditCheck.Blocked;

        var created = Domain.CreditCheck.Create(customer.Id, order.Id, requested, result);
        if (created.IsFailure)
        {
            return Result<CreditCheckResponse>.Failure(created.Error!);
        }

        var check = created.Value!;
        _checks.Add(check);

        await _outbox.AddAsync("CreditCheck", check.Id, nameof(OrderCreditChecked),
            new OrderCreditChecked(_tenant.TenantId, order.Id, customer.Id, requested,
                result, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<CreditCheckResponse>.Success(CreditCheckResponse.From(check));
    }
}
