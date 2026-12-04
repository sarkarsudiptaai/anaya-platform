using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Fulfilments;

/// <summary>Marks a PICKED fulfilment packed.</summary>
public sealed record MarkFulfilmentPackedCommand(Guid FulfilmentId)
    : ICommand<FulfilmentResponse>;

public sealed class MarkFulfilmentPackedCommandValidator
    : AbstractValidator<MarkFulfilmentPackedCommand>
{
    public MarkFulfilmentPackedCommandValidator()
    {
        RuleFor(x => x.FulfilmentId).NotEmpty();
    }
}

public sealed class MarkFulfilmentPackedCommandHandler
    : IRequestHandler<MarkFulfilmentPackedCommand, Result<FulfilmentResponse>>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IUnitOfWork _uow;

    public MarkFulfilmentPackedCommandHandler(IFulfilmentRepository fulfilments,
        IUnitOfWork uow)
    {
        _fulfilments = fulfilments;
        _uow = uow;
    }

    public async Task<Result<FulfilmentResponse>> Handle(MarkFulfilmentPackedCommand cmd,
        CancellationToken ct)
    {
        var fulfilment = await _fulfilments.GetByIdAsync(cmd.FulfilmentId, ct);
        if (fulfilment is null)
        {
            return Result<FulfilmentResponse>.Failure(Errors.NotFound("Fulfilment"));
        }

        var moved = fulfilment.MarkPacked();
        if (moved.IsFailure)
        {
            return Result<FulfilmentResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<FulfilmentResponse>.Success(FulfilmentResponse.From(fulfilment));
    }
}
