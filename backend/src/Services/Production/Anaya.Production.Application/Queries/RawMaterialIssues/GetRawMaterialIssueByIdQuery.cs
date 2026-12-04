using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.RawMaterialIssues;

/// <summary>One raw-material issue by id.</summary>
public sealed record GetRawMaterialIssueByIdQuery(Guid RawMaterialIssueId) : IQuery<RawMaterialIssueResponse>;

public sealed class GetRawMaterialIssueByIdQueryValidator : AbstractValidator<GetRawMaterialIssueByIdQuery>
{
    public GetRawMaterialIssueByIdQueryValidator()
    {
        RuleFor(x => x.RawMaterialIssueId).NotEmpty();
    }
}

public sealed class GetRawMaterialIssueByIdQueryHandler : IRequestHandler<GetRawMaterialIssueByIdQuery, Result<RawMaterialIssueResponse>>
{
    private readonly IRawMaterialIssueRepository _issues;

    public GetRawMaterialIssueByIdQueryHandler(IRawMaterialIssueRepository issues)
    {
        _issues = issues;
    }

    public async Task<Result<RawMaterialIssueResponse>> Handle(GetRawMaterialIssueByIdQuery query, CancellationToken ct)
    {
        var issue = await _issues.GetByIdAsync(query.RawMaterialIssueId, ct);
        if (issue is null)
        {
            return Result<RawMaterialIssueResponse>.Failure(Errors.NotFound($"Raw material issue {query.RawMaterialIssueId} was not found."));
        }

        return Result<RawMaterialIssueResponse>.Success(RawMaterialIssueResponse.From(issue));
    }
}
