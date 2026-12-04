using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Picks;

/// <summary>
/// Removes a line from a pick — correcting a mistake before the work is
/// done. Allowed while the pick is DRAFT or IN_PROGRESS; a COMPLETED or
/// CANCELLED pick's lines are the record and stay.
/// </summary>
public sealed record RemovePickLineCommand(Guid PickId, Guid PickLineId) : ICommand;

public sealed class RemovePickLineCommandValidator : AbstractValidator<RemovePickLineCommand>
{
    public RemovePickLineCommandValidator()
    {
        RuleFor(x => x.PickId).NotEmpty();
        RuleFor(x => x.PickLineId).NotEmpty();
    }
}

public sealed class RemovePickLineCommandHandler : IRequestHandler<RemovePickLineCommand, Result>
{
    private readonly IPickRepository _picks;
    private readonly IPickLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public RemovePickLineCommandHandler(IPickRepository picks, IPickLineRepository lines,
        IUnitOfWork uow)
    {
        _picks = picks;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result> Handle(RemovePickLineCommand cmd, CancellationToken ct)
    {
        var pick = await _picks.GetByIdAsync(cmd.PickId, ct);
        if (pick is null)
        {
            return Result.Failure(Errors.NotFound("Pick"));
        }

        if (pick.Status is Domain.Pick.Completed or Domain.Pick.Cancelled)
        {
            return Result.Failure(Errors.Validation(
                $"Lines cannot be removed from a {pick.Status} pick."));
        }

        var line = await _lines.GetByIdAsync(cmd.PickLineId, ct);
        if (line is null || line.PickId != cmd.PickId)
        {
            return Result.Failure(Errors.NotFound("PickLine"));
        }

        _lines.Remove(line);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
