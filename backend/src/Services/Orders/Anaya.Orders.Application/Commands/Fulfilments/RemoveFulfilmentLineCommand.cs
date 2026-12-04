using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.Fulfilments;

/// <summary>Removes a line from a DRAFT fulfilment.</summary>
public sealed record RemoveFulfilmentLineCommand(Guid FulfilmentId, Guid FulfilmentLineId)
    : ICommand;

public sealed class RemoveFulfilmentLineCommandValidator
    : AbstractValidator<RemoveFulfilmentLineCommand>
{
    public RemoveFulfilmentLineCommandValidator()
    {
        RuleFor(x => x.FulfilmentId).NotEmpty();
        RuleFor(x => x.FulfilmentLineId).NotEmpty();
    }
}

public sealed class RemoveFulfilmentLineCommandHandler
    : IRequestHandler<RemoveFulfilmentLineCommand, Result>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IFulfilmentLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public RemoveFulfilmentLineCommandHandler(IFulfilmentRepository fulfilments,
        IFulfilmentLineRepository lines, IUnitOfWork uow)
    {
        _fulfilments = fulfilments;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result> Handle(RemoveFulfilmentLineCommand cmd, CancellationToken ct)
    {
        var fulfilment = await _fulfilments.GetByIdAsync(cmd.FulfilmentId, ct);
        if (fulfilment is null)
        {
            return Result.Failure(Errors.NotFound("Fulfilment"));
        }

        if (fulfilment.Status != Domain.Fulfilment.Draft)
        {
            return Result.Failure(Errors.Validation(
                $"Lines can only be removed from a DRAFT fulfilment (current status: {fulfilment.Status})."));
        }

        var line = await _lines.GetByIdAsync(cmd.FulfilmentLineId, ct);
        if (line is null || line.FulfilmentId != cmd.FulfilmentId)
        {
            return Result.Failure(Errors.NotFound("FulfilmentLine"));
        }

        _lines.Remove(line);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
