using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Orders.Application.Commands.Orders;

/// <summary>
/// Creates a DRAFT order. OrderNumber and IdempotencyKey are both unique — a
/// duplicate returns 409, and a repeated idempotency key returns the original
/// order instead of creating a second one. The channel must exist; a B2B
/// customer, when given, must exist. CustomerId/StoreId are cross-service
/// references and are not validated. The total starts at 0 and is re-derived
/// as lines are added. No outbox event: a DRAFT order is internal until it
/// is confirmed.
/// </summary>
public sealed record CreateOrderCommand(CreateOrderRequest Request)
    : ICommand<OrderResponse>;

public sealed class CreateOrderCommandValidator : AbstractValidator<CreateOrderCommand>
{
    public CreateOrderCommandValidator()
    {
        RuleFor(x => x.Request.OrderNumber).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.ChannelId).NotEmpty();
        RuleFor(x => x.Request.B2bCustomerId).NotEmpty()
            .When(x => x.Request.B2bCustomerId.HasValue);
        RuleFor(x => x.Request.CustomerId).NotEmpty()
            .When(x => x.Request.CustomerId.HasValue);
        RuleFor(x => x.Request.StoreId).NotEmpty()
            .When(x => x.Request.StoreId.HasValue);
        RuleFor(x => x.Request.OrderDate).NotEqual(default(DateOnly));
        RuleFor(x => x.Request.IdempotencyKey).NotEmpty().MaximumLength(128);
    }
}

public sealed class CreateOrderCommandHandler
    : IRequestHandler<CreateOrderCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IChannelRepository _channels;
    private readonly IB2bCustomerRepository _customers;
    private readonly IUnitOfWork _uow;

    public CreateOrderCommandHandler(IOrderRepository orders, IChannelRepository channels,
        IB2bCustomerRepository customers, IUnitOfWork uow)
    {
        _orders = orders;
        _channels = channels;
        _customers = customers;
        _uow = uow;
    }

    public async Task<Result<OrderResponse>> Handle(CreateOrderCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _channels.GetByIdAsync(request.ChannelId, ct) is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("Channel"));
        }

        if (request.B2bCustomerId.HasValue
            && await _customers.GetByIdAsync(request.B2bCustomerId.Value, ct) is null)
        {
            return Result<OrderResponse>.Failure(Errors.NotFound("B2bCustomer"));
        }

        if (await _orders.ExistsAsync(o => o.OrderNumber == request.OrderNumber, ct))
        {
            return Result<OrderResponse>.Failure(Errors.Conflict(
                $"Order {request.OrderNumber} already exists."));
        }

        var existing = await _orders.ListAsync(
            o => o.IdempotencyKey == request.IdempotencyKey,
            new PaginationParams(1, 1), ct);
        if (existing.Total > 0)
        {
            return Result<OrderResponse>.SuccessReplay(OrderResponse.From(existing.Items[0]));
        }

        var created = Domain.Order.Create(request.OrderNumber, request.ChannelId,
            request.B2bCustomerId, request.CustomerId, request.StoreId, request.OrderDate,
            request.IdempotencyKey);
        if (created.IsFailure)
        {
            return Result<OrderResponse>.Failure(created.Error!);
        }

        var order = created.Value!;
        _orders.Add(order);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<OrderResponse>.Failure(Errors.Conflict(
                $"Order {request.OrderNumber} already exists."));
        }

        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
