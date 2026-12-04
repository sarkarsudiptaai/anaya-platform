using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Queries.Refunds;

/// <summary>Paged refunds of one return, optionally filtered by status.</summary>
public sealed record ListRefundsQuery(Guid ReturnId, PaginationParams Paging,
    string? Status) : IQuery<PagedResult<RefundResponse>>;

public sealed class ListRefundsQueryValidator : AbstractValidator<ListRefundsQuery>
{
    public ListRefundsQueryValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null || s is Domain.Refund.Pending
                or Domain.Refund.Approved or Domain.Refund.Processed
                or Domain.Refund.Failed)
            .WithMessage("Status must be PENDING, APPROVED, PROCESSED or FAILED.");
    }
}

public sealed class ListRefundsQueryHandler
    : IRequestHandler<ListRefundsQuery, Result<PagedResult<RefundResponse>>>
{
    private readonly IReturnRepository _returns;
    private readonly IRefundRepository _refunds;

    public ListRefundsQueryHandler(IReturnRepository returns, IRefundRepository refunds)
    {
        _returns = returns;
        _refunds = refunds;
    }

    public async Task<Result<PagedResult<RefundResponse>>> Handle(ListRefundsQuery query,
        CancellationToken ct)
    {
        if (await _returns.GetByIdAsync(query.ReturnId, ct) is null)
        {
            return Result<PagedResult<RefundResponse>>.Failure(Errors.NotFound("Return"));
        }

        var page = await _refunds.ListAsync(r => r.ReturnId == query.ReturnId
                && (query.Status == null || r.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<RefundResponse>>.Success(
            new PagedResult<RefundResponse>(
                page.Items.Select(RefundResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
