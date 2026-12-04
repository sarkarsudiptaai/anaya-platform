using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.WorkCentres;

/// <summary>
/// Deletes a work centre (hard delete). Unguarded: no table references work
/// centres yet, so nothing can be using one. If a later step links work orders
/// to work centres, this must gain the same in-use → 409 guard the other
/// masters use.
/// </summary>
public sealed record DeleteWorkCentreCommand(Guid WorkCentreId) : ICommand;

public sealed class DeleteWorkCentreCommandValidator : AbstractValidator<DeleteWorkCentreCommand>
{
    public DeleteWorkCentreCommandValidator()
    {
        RuleFor(x => x.WorkCentreId).NotEmpty();
    }
}

public sealed class DeleteWorkCentreCommandHandler : IRequestHandler<DeleteWorkCentreCommand, Result>
{
    private readonly IWorkCentreRepository _workCentres;
    private readonly IUnitOfWork _uow;

    public DeleteWorkCentreCommandHandler(IWorkCentreRepository workCentres, IUnitOfWork uow)
    {
        _workCentres = workCentres;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteWorkCentreCommand cmd, CancellationToken ct)
    {
        var workCentre = await _workCentres.GetByIdAsync(cmd.WorkCentreId, ct);
        if (workCentre is null)
        {
            return Result.Failure(Errors.NotFound($"Work centre {cmd.WorkCentreId} was not found."));
        }

        _workCentres.Remove(workCentre);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
