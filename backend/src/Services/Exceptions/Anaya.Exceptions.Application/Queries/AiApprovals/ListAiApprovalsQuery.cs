using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.AiApprovals;

/// <summary>
/// Paged approval list, filterable by recommendation, approver and decision.
/// </summary>
public sealed record ListAiApprovalsQuery(PaginationParams Paging,
    Guid? RecommendationId, Guid? Approver, string? Decision)
    : IQuery<PagedResult<AiApprovalResponse>>;

public sealed class ListAiApprovalsQueryValidator
    : AbstractValidator<ListAiApprovalsQuery>
{
    public ListAiApprovalsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Decision).Must(d => d is null
                or Domain.AiApproval.Approved or Domain.AiApproval.Rejected)
            .WithMessage("Decision must be APPROVED or REJECTED.");
    }
}

public sealed class ListAiApprovalsQueryHandler
    : IRequestHandler<ListAiApprovalsQuery, Result<PagedResult<AiApprovalResponse>>>
{
    private readonly IAiApprovalRepository _approvals;

    public ListAiApprovalsQueryHandler(IAiApprovalRepository approvals)
    {
        _approvals = approvals;
    }

    public async Task<Result<PagedResult<AiApprovalResponse>>> Handle(
        ListAiApprovalsQuery query, CancellationToken ct)
    {
        var page = await _approvals.ListAsync(a =>
            (query.RecommendationId == null
                || a.RecommendationId == query.RecommendationId)
            && (query.Approver == null || a.Approver == query.Approver)
            && (query.Decision == null || a.Decision == query.Decision),
            query.Paging, ct);
        return Result<PagedResult<AiApprovalResponse>>.Success(
            new PagedResult<AiApprovalResponse>(
                page.Items.Select(AiApprovalResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
