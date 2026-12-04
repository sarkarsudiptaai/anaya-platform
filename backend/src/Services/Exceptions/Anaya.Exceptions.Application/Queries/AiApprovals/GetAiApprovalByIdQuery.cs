using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.AiApprovals;

public sealed record GetAiApprovalByIdQuery(Guid AiApprovalId)
    : IQuery<AiApprovalResponse>;

public sealed class GetAiApprovalByIdQueryValidator
    : AbstractValidator<GetAiApprovalByIdQuery>
{
    public GetAiApprovalByIdQueryValidator()
    {
        RuleFor(x => x.AiApprovalId).NotEmpty();
    }
}

public sealed class GetAiApprovalByIdQueryHandler
    : IRequestHandler<GetAiApprovalByIdQuery, Result<AiApprovalResponse>>
{
    private readonly IAiApprovalRepository _approvals;

    public GetAiApprovalByIdQueryHandler(IAiApprovalRepository approvals)
    {
        _approvals = approvals;
    }

    public async Task<Result<AiApprovalResponse>> Handle(
        GetAiApprovalByIdQuery query, CancellationToken ct)
    {
        var approval = await _approvals.GetByIdAsync(query.AiApprovalId, ct);
        if (approval is null)
        {
            return Result<AiApprovalResponse>.Failure(
                Errors.NotFound("AiApproval"));
        }

        return Result<AiApprovalResponse>.Success(AiApprovalResponse.From(approval));
    }
}
