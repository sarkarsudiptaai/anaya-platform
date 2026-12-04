using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Picks;

/// <summary>
/// Cancels a DRAFT or IN_PROGRESS pick — the order is not going to be picked
/// (cancelled order, short stock handled elsewhere). A COMPLETED pick cannot
/// be cancelled: the goods are already collected. No outbox event: a
/// cancellation is the absence of a pick, and Orders owns the order state.
/// </summary>
public sealed record CancelPickCommand(Guid PickId) : ICommand<PickResponse>;

public sealed class CancelPickCommandValidator : AbstractValidator<CancelPickCommand>
{
    public CancelPickCommandValidator()
    {
        RuleFor(x => x.PickId).NotEmpty();
    }
}

public sealed class CancelPickCommandHandler
    : IRequestHandler<CancelPickCommand, Result<PickResponse>>
{
    private readonly IPickRepository _picks;
    private readonly IUnitOfWork _uow;

    public CancelPickCommandHandler(IPickRepository picks, IUnitOfWork uow)
    {
        _picks = picks;
        _uow = uow;
    }

    public async Task<Result<PickResponse>> Handle(CancelPickCommand cmd, CancellationToken ct)
    {
        var pick = await _picks.GetByIdAsync(cmd.PickId, ct);
        if (pick is null)
        {
            return Result<PickResponse>.Failure(Errors.NotFound("Pick"));
        }

        var cancelled = pick.Cancel();
        if (cancelled.IsFailure)
        {
            return Result<PickResponse>.Failure(cancelled.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<PickResponse>.Success(PickResponse.From(pick));
    }
}
