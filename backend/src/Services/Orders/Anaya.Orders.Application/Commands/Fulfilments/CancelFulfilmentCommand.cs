using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Fulfilments;

/// <summary>
/// Cancels a DRAFT, PICKED or PACKED fulfilment. A dispatched fulfilment
/// cannot be cancelled — its stock has already left; a return goes through
/// Returns. Cancelling releases the planned quantities from the
/// over-fulfilment guard (cancelled fulfilments plan nothing).
/// </summary>
public sealed record CancelFulfilmentCommand(Guid FulfilmentId)
    : ICommand<FulfilmentResponse>;

public sealed class CancelFulfilmentCommandValidator
    : AbstractValidator<CancelFulfilmentCommand>
{
    public CancelFulfilmentCommandValidator()
    {
        RuleFor(x => x.FulfilmentId).NotEmpty();
    }
}

public sealed class CancelFulfilmentCommandHandler
    : IRequestHandler<CancelFulfilmentCommand, Result<FulfilmentResponse>>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IUnitOfWork _uow;

    public CancelFulfilmentCommandHandler(IFulfilmentRepository fulfilments, IUnitOfWork uow)
    {
        _fulfilments = fulfilments;
        _uow = uow;
    }

    public async Task<Result<FulfilmentResponse>> Handle(CancelFulfilmentCommand cmd,
        CancellationToken ct)
    {
        var fulfilment = await _fulfilments.GetByIdAsync(cmd.FulfilmentId, ct);
        if (fulfilment is null)
        {
            return Result<FulfilmentResponse>.Failure(Errors.NotFound("Fulfilment"));
        }

        var moved = fulfilment.Cancel();
        if (moved.IsFailure)
        {
            return Result<FulfilmentResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<FulfilmentResponse>.Success(FulfilmentResponse.From(fulfilment));
    }
}
