using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Production.Application.Commands.WorkCentres;

/// <summary>Creates a work centre. The code is unique per tenant.</summary>
public sealed record CreateWorkCentreCommand(CreateWorkCentreRequest Request) : ICommand<WorkCentreResponse>;

public sealed class CreateWorkCentreCommandValidator : AbstractValidator<CreateWorkCentreCommand>
{
    public CreateWorkCentreCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.CapacityPerDay).GreaterThanOrEqualTo(0)
            .When(x => x.Request.CapacityPerDay.HasValue);
    }
}

public sealed class CreateWorkCentreCommandHandler : IRequestHandler<CreateWorkCentreCommand, Result<WorkCentreResponse>>
{
    private readonly IWorkCentreRepository _workCentres;
    private readonly IUnitOfWork _uow;

    public CreateWorkCentreCommandHandler(IWorkCentreRepository workCentres, IUnitOfWork uow)
    {
        _workCentres = workCentres;
        _uow = uow;
    }

    public async Task<Result<WorkCentreResponse>> Handle(CreateWorkCentreCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _workCentres.ExistsAsync(w => w.Code == request.Code, ct))
        {
            return Result<WorkCentreResponse>.Failure(Errors.Conflict($"Work centre code '{request.Code}' already exists."));
        }

        var created = Domain.WorkCentre.Create(request.Code, request.Name,
            request.CapacityPerDay, request.CalendarJson);
        if (created.IsFailure)
        {
            return Result<WorkCentreResponse>.Failure(created.Error!);
        }

        var workCentre = created.Value!;
        _workCentres.Add(workCentre);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<WorkCentreResponse>.Failure(Errors.Conflict($"Work centre code '{request.Code}' already exists."));
        }

        return Result<WorkCentreResponse>.Success(WorkCentreResponse.From(workCentre));
    }
}
