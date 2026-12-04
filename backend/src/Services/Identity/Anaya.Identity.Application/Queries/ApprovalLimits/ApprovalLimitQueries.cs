using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Queries.ApprovalLimits;

public sealed record ListApprovalLimitsQuery(PaginationParams Paging, Guid? RoleId)
    : IQuery<PagedResult<ApprovalLimitDto>>;

public sealed class ListApprovalLimitsQueryValidator : AbstractValidator<ListApprovalLimitsQuery>
{
    public ListApprovalLimitsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListApprovalLimitsQueryHandler
    : IRequestHandler<ListApprovalLimitsQuery, Result<PagedResult<ApprovalLimitDto>>>
{
    private readonly IRepository<ApprovalLimit> _limits;

    public ListApprovalLimitsQueryHandler(IRepository<ApprovalLimit> limits)
    {
        _limits = limits;
    }

    public async Task<Result<PagedResult<ApprovalLimitDto>>> Handle(ListApprovalLimitsQuery query,
        CancellationToken ct)
    {
        var page = query.RoleId is null
            ? await _limits.ListAsync(null, query.Paging, ct)
            : await _limits.ListAsync(a => a.RoleId == query.RoleId.Value, query.Paging, ct);
        return Result<PagedResult<ApprovalLimitDto>>.Success(new PagedResult<ApprovalLimitDto>(
            page.Items.Select(ApprovalLimitDto.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
