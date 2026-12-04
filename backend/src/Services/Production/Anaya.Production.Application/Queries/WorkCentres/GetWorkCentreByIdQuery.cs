using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.WorkCentres;

/// <summary>One work centre by id.</summary>
public sealed record GetWorkCentreByIdQuery(Guid WorkCentreId) : IQuery<WorkCentreResponse>;

public sealed class GetWorkCentreByIdQueryValidator : AbstractValidator<GetWorkCentreByIdQuery>
{
    public GetWorkCentreByIdQueryValidator()
    {
        RuleFor(x => x.WorkCentreId).NotEmpty();
    }
}

public sealed class GetWorkCentreByIdQueryHandler : IRequestHandler<GetWorkCentreByIdQuery, Result<WorkCentreResponse>>
{
    private readonly IWorkCentreRepository _workCentres;

    public GetWorkCentreByIdQueryHandler(IWorkCentreRepository workCentres)
    {
        _workCentres = workCentres;
    }

    public async Task<Result<WorkCentreResponse>> Handle(GetWorkCentreByIdQuery query, CancellationToken ct)
    {
        var workCentre = await _workCentres.GetByIdAsync(query.WorkCentreId, ct);
        if (workCentre is null)
        {
            return Result<WorkCentreResponse>.Failure(Errors.NotFound($"Work centre {query.WorkCentreId} was not found."));
        }

        return Result<WorkCentreResponse>.Success(WorkCentreResponse.From(workCentre));
    }
}
