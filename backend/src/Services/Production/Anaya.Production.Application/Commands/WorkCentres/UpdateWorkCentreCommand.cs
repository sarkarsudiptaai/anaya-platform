using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.WorkCentres;

/// <summary>Updates a work centre's name, daily capacity and calendar. The code never changes.</summary>
public sealed record UpdateWorkCentreCommand(Guid WorkCentreId, UpdateWorkCentreRequest Request) : ICommand<WorkCentreResponse>;

public sealed class UpdateWorkCentreCommandValidator : AbstractValidator<UpdateWorkCentreCommand>
{
    public UpdateWorkCentreCommandValidator()
    {
        RuleFor(x => x.WorkCentreId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.CapacityPerDay).GreaterThanOrEqualTo(0)
            .When(x => x.Request.CapacityPerDay.HasValue);
    }
}

public sealed class UpdateWorkCentreCommandHandler : IRequestHandler<UpdateWorkCentreCommand, Result<WorkCentreResponse>>
{
    private readonly IWorkCentreRepository _workCentres;
    private readonly IUnitOfWork _uow;

    public UpdateWorkCentreCommandHandler(IWorkCentreRepository workCentres, IUnitOfWork uow)
    {
        _workCentres = workCentres;
        _uow = uow;
    }

    public async Task<Result<WorkCentreResponse>> Handle(UpdateWorkCentreCommand cmd, CancellationToken ct)
    {
        var workCentre = await _workCentres.GetByIdAsync(cmd.WorkCentreId, ct);
        if (workCentre is null)
        {
            return Result<WorkCentreResponse>.Failure(Errors.NotFound($"Work centre {cmd.WorkCentreId} was not found."));
        }

        var updated = workCentre.Update(cmd.Request.Name, cmd.Request.CapacityPerDay, cmd.Request.CalendarJson);
        if (updated.IsFailure)
        {
            return Result<WorkCentreResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<WorkCentreResponse>.Success(WorkCentreResponse.From(workCentre));
    }
}
