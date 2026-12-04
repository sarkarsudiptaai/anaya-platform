using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Queries.Inspections;

/// <summary>One inspection by id.</summary>
public sealed record GetInspectionByIdQuery(Guid InspectionId) : IQuery<InspectionResponse>;

public sealed class GetInspectionByIdQueryValidator
    : AbstractValidator<GetInspectionByIdQuery>
{
    public GetInspectionByIdQueryValidator()
    {
        RuleFor(x => x.InspectionId).NotEmpty();
    }
}

public sealed class GetInspectionByIdQueryHandler
    : IRequestHandler<GetInspectionByIdQuery, Result<InspectionResponse>>
{
    private readonly IInspectionRepository _inspections;

    public GetInspectionByIdQueryHandler(IInspectionRepository inspections)
    {
        _inspections = inspections;
    }

    public async Task<Result<InspectionResponse>> Handle(GetInspectionByIdQuery query,
        CancellationToken ct)
    {
        var inspection = await _inspections.GetByIdAsync(query.InspectionId, ct);
        if (inspection is null)
        {
            return Result<InspectionResponse>.Failure(Errors.NotFound("Inspection"));
        }

        return Result<InspectionResponse>.Success(InspectionResponse.From(inspection));
    }
}
