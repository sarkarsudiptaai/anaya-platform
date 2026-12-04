using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Fulfilments;

/// <summary>Marks a DRAFT fulfilment picked. The handler requires at least one line first.</summary>
public sealed record MarkFulfilmentPickedCommand(Guid FulfilmentId)
    : ICommand<FulfilmentResponse>;

public sealed class MarkFulfilmentPickedCommandValidator
    : AbstractValidator<MarkFulfilmentPickedCommand>
{
    public MarkFulfilmentPickedCommandValidator()
    {
        RuleFor(x => x.FulfilmentId).NotEmpty();
    }
}

public sealed class MarkFulfilmentPickedCommandHandler
    : IRequestHandler<MarkFulfilmentPickedCommand, Result<FulfilmentResponse>>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IFulfilmentLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public MarkFulfilmentPickedCommandHandler(IFulfilmentRepository fulfilments,
        IFulfilmentLineRepository lines, IUnitOfWork uow)
    {
        _fulfilments = fulfilments;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<FulfilmentResponse>> Handle(MarkFulfilmentPickedCommand cmd,
        CancellationToken ct)
    {
        var fulfilment = await _fulfilments.GetByIdAsync(cmd.FulfilmentId, ct);
        if (fulfilment is null)
        {
            return Result<FulfilmentResponse>.Failure(Errors.NotFound("Fulfilment"));
        }

        if (fulfilment.Status != Domain.Fulfilment.Draft)
        {
            return Result<FulfilmentResponse>.Failure(Errors.Validation(
                $"Only a DRAFT fulfilment can be marked picked (current status: {fulfilment.Status})."));
        }

        var lines = await FulfilmentLinesHelper.ListAllAsync(_lines, cmd.FulfilmentId, ct);
        if (lines.Count == 0)
        {
            return Result<FulfilmentResponse>.Failure(Errors.Validation(
                "A fulfilment cannot be picked without at least one line."));
        }

        var moved = fulfilment.MarkPicked();
        if (moved.IsFailure)
        {
            return Result<FulfilmentResponse>.Failure(moved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<FulfilmentResponse>.Success(FulfilmentResponse.From(fulfilment));
    }
}
