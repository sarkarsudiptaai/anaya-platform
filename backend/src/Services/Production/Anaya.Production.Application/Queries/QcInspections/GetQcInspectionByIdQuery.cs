using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.QcInspections;

/// <summary>One QC inspection by id.</summary>
public sealed record GetQcInspectionByIdQuery(Guid QcInspectionId) : IQuery<QcInspectionResponse>;

public sealed class GetQcInspectionByIdQueryValidator : AbstractValidator<GetQcInspectionByIdQuery>
{
    public GetQcInspectionByIdQueryValidator()
    {
        RuleFor(x => x.QcInspectionId).NotEmpty();
    }
}

public sealed class GetQcInspectionByIdQueryHandler : IRequestHandler<GetQcInspectionByIdQuery, Result<QcInspectionResponse>>
{
    private readonly IQcInspectionRepository _inspections;

    public GetQcInspectionByIdQueryHandler(IQcInspectionRepository inspections)
    {
        _inspections = inspections;
    }

    public async Task<Result<QcInspectionResponse>> Handle(GetQcInspectionByIdQuery query, CancellationToken ct)
    {
        var inspection = await _inspections.GetByIdAsync(query.QcInspectionId, ct);
        if (inspection is null)
        {
            return Result<QcInspectionResponse>.Failure(Errors.NotFound($"QC inspection {query.QcInspectionId} was not found."));
        }

        return Result<QcInspectionResponse>.Success(QcInspectionResponse.From(inspection));
    }
}
