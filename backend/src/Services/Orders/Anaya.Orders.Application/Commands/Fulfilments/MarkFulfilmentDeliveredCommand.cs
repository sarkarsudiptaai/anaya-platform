using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Fulfilments;

/// <summary>Marks a DISPATCHED fulfilment delivered (driven by the delivery completing).</summary>
public sealed record MarkFulfilmentDeliveredCommand(Guid FulfilmentId)
    : ICommand<FulfilmentResponse>;

public sealed class MarkFulfilmentDeliveredCommandValidator
    : AbstractValidator<MarkFulfilmentDeliveredCommand>
{
    public MarkFulfilmentDeliveredCommandValidator()
    {
        RuleFor(x => x.FulfilmentId).NotEmpty();
    }
}

public sealed class MarkFulfilmentDeliveredCommandHandler
    : IRequestHandler<MarkFulfilmentDeliveredCommand, Result<FulfilmentResponse>>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IUnitOfWork _uow;

    public MarkFulfilmentDeliveredCommandHandler(IFulfilmentRepository fulfilments,
        IUnitOfWork uow)
    {
        _fulfilments = fulfilments;
        _uow = uow;
    }

    public async Task<Result<FulfilmentResponse>> Handle(MarkFulfilmentDeliveredCommand cmd,
        CancellationToken ct)
    {
        var fulfilment = await _fulfilments.GetByIdAsync(cmd.FulfilmentId, ct);
        if (fulfilment is null)
        {
            return Result<FulfilmentResponse>.Failure(Errors.NotFound("Fulfilment"));
        }

        var moved = fulfilment.MarkDelivered();
        if (moved.IsFailure)
        {
            return Result<FulfilmentResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<FulfilmentResponse>.Success(FulfilmentResponse.From(fulfilment));
    }
}
