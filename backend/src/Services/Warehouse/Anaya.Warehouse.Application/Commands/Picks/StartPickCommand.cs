using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Picks;

/// <summary>Starts a DRAFT pick: the collection work begins. Wrong-state → 400.</summary>
public sealed record StartPickCommand(Guid PickId) : ICommand<PickResponse>;

public sealed class StartPickCommandValidator : AbstractValidator<StartPickCommand>
{
    public StartPickCommandValidator()
    {
        RuleFor(x => x.PickId).NotEmpty();
    }
}

public sealed class StartPickCommandHandler
    : IRequestHandler<StartPickCommand, Result<PickResponse>>
{
    private readonly IPickRepository _picks;
    private readonly IUnitOfWork _uow;

    public StartPickCommandHandler(IPickRepository picks, IUnitOfWork uow)
    {
        _picks = picks;
        _uow = uow;
    }

    public async Task<Result<PickResponse>> Handle(StartPickCommand cmd, CancellationToken ct)
    {
        var pick = await _picks.GetByIdAsync(cmd.PickId, ct);
        if (pick is null)
        {
            return Result<PickResponse>.Failure(Errors.NotFound("Pick"));
        }

        var started = pick.Start();
        if (started.IsFailure)
        {
            return Result<PickResponse>.Failure(started.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<PickResponse>.Success(PickResponse.From(pick));
    }
}
