using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Fulfilments;

/// <summary>
/// Creates a DRAFT fulfilment for an order. The order must be CONFIRMED or
/// ALLOCATED — a fulfilment is picking work, and picking only starts once the
/// order is confirmed (and, normally, allocated). No outbox event: a DRAFT
/// fulfilment is internal until it dispatches.
/// </summary>
public sealed record CreateFulfilmentCommand(CreateFulfilmentRequest Request)
    : ICommand<FulfilmentResponse>;

public sealed class CreateFulfilmentCommandValidator
    : AbstractValidator<CreateFulfilmentCommand>
{
    public CreateFulfilmentCommandValidator()
    {
        RuleFor(x => x.Request.OrderId).NotEmpty();
        RuleFor(x => x.Request.WarehouseId).NotEmpty()
            .When(x => x.Request.WarehouseId.HasValue);
    }
}

public sealed class CreateFulfilmentCommandHandler
    : IRequestHandler<CreateFulfilmentCommand, Result<FulfilmentResponse>>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public CreateFulfilmentCommandHandler(IFulfilmentRepository fulfilments,
        IOrderRepository orders, IUnitOfWork uow)
    {
        _fulfilments = fulfilments;
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result<FulfilmentResponse>> Handle(CreateFulfilmentCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var order = await _orders.GetByIdAsync(request.OrderId, ct);
        if (order is null)
        {
            return Result<FulfilmentResponse>.Failure(Errors.NotFound("Order"));
        }

        if (order.Status is not (Domain.Order.Confirmed or Domain.Order.Allocated))
        {
            return Result<FulfilmentResponse>.Failure(Errors.Validation(
                $"A fulfilment can only be created for a CONFIRMED or ALLOCATED order " +
                $"(current status: {order.Status})."));
        }

        var created = Domain.Fulfilment.Create(request.OrderId, request.WarehouseId);
        if (created.IsFailure)
        {
            return Result<FulfilmentResponse>.Failure(created.Error!);
        }

        var fulfilment = created.Value!;
        _fulfilments.Add(fulfilment);
        await _uow.SaveChangesAsync(ct);
        return Result<FulfilmentResponse>.Success(FulfilmentResponse.From(fulfilment));
    }
}
