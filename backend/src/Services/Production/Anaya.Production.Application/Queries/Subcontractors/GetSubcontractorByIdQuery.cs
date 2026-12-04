using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.Subcontractors;

/// <summary>One subcontractor by id.</summary>
public sealed record GetSubcontractorByIdQuery(Guid SubcontractorId) : IQuery<SubcontractorResponse>;

public sealed class GetSubcontractorByIdQueryValidator : AbstractValidator<GetSubcontractorByIdQuery>
{
    public GetSubcontractorByIdQueryValidator()
    {
        RuleFor(x => x.SubcontractorId).NotEmpty();
    }
}

public sealed class GetSubcontractorByIdQueryHandler : IRequestHandler<GetSubcontractorByIdQuery, Result<SubcontractorResponse>>
{
    private readonly ISubcontractorRepository _subcontractors;

    public GetSubcontractorByIdQueryHandler(ISubcontractorRepository subcontractors)
    {
        _subcontractors = subcontractors;
    }

    public async Task<Result<SubcontractorResponse>> Handle(GetSubcontractorByIdQuery query, CancellationToken ct)
    {
        var subcontractor = await _subcontractors.GetByIdAsync(query.SubcontractorId, ct);
        if (subcontractor is null)
        {
            return Result<SubcontractorResponse>.Failure(Errors.NotFound($"Subcontractor {query.SubcontractorId} was not found."));
        }

        return Result<SubcontractorResponse>.Success(SubcontractorResponse.From(subcontractor));
    }
}
