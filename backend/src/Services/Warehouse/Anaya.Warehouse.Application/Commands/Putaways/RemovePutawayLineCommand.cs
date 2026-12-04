using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Putaways;

/// <summary>
/// Removes a line from a putaway — correcting a mistake before the work is
/// done. Allowed while the putaway is DRAFT or IN_PROGRESS; a COMPLETED
/// putaway's lines are the record of what was put away and stay.
/// </summary>
public sealed record RemovePutawayLineCommand(Guid PutawayId, Guid PutawayLineId) : ICommand;

public sealed class RemovePutawayLineCommandValidator
    : AbstractValidator<RemovePutawayLineCommand>
{
    public RemovePutawayLineCommandValidator()
    {
        RuleFor(x => x.PutawayId).NotEmpty();
        RuleFor(x => x.PutawayLineId).NotEmpty();
    }
}

public sealed class RemovePutawayLineCommandHandler
    : IRequestHandler<RemovePutawayLineCommand, Result>
{
    private readonly IPutawayRepository _putaways;
    private readonly IPutawayLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public RemovePutawayLineCommandHandler(IPutawayRepository putaways,
        IPutawayLineRepository lines, IUnitOfWork uow)
    {
        _putaways = putaways;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result> Handle(RemovePutawayLineCommand cmd, CancellationToken ct)
    {
        var putaway = await _putaways.GetByIdAsync(cmd.PutawayId, ct);
        if (putaway is null)
        {
            return Result.Failure(Errors.NotFound("Putaway"));
        }

        if (putaway.Status == Domain.Putaway.Completed)
        {
            return Result.Failure(Errors.Validation(
                "Lines cannot be removed from a COMPLETED putaway."));
        }

        var line = await _lines.GetByIdAsync(cmd.PutawayLineId, ct);
        if (line is null || line.PutawayId != cmd.PutawayId)
        {
            return Result.Failure(Errors.NotFound("PutawayLine"));
        }

        _lines.Remove(line);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
