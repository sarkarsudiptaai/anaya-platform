using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.ReasonCodes;

/// <summary>Paged reason-code list, filterable by category.</summary>
public sealed record ListReasonCodesQuery(PaginationParams Paging, string? Category)
    : IQuery<PagedResult<ReasonCodeResponse>>;

public sealed class ListReasonCodesQueryValidator : AbstractValidator<ListReasonCodesQuery>
{
    public ListReasonCodesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Category).Must(c => c is null
                or Domain.ReasonCode.Return or Domain.ReasonCode.Adjustment
                or Domain.ReasonCode.Scrap or Domain.ReasonCode.Damage)
            .WithMessage("Category must be RETURN, ADJUSTMENT, SCRAP or DAMAGE.")
            .When(x => x.Category is not null);
    }
}

public sealed class ListReasonCodesQueryHandler : IRequestHandler<ListReasonCodesQuery, Result<PagedResult<ReasonCodeResponse>>>
{
    private readonly IReasonCodeRepository _reasonCodes;

    public ListReasonCodesQueryHandler(IReasonCodeRepository reasonCodes)
    {
        _reasonCodes = reasonCodes;
    }

    public async Task<Result<PagedResult<ReasonCodeResponse>>> Handle(ListReasonCodesQuery query, CancellationToken ct)
    {
        var page = await _reasonCodes.ListAsync(r =>
            query.Category == null || r.Category == query.Category,
            query.Paging, ct);
        return Result<PagedResult<ReasonCodeResponse>>.Success(new PagedResult<ReasonCodeResponse>(
            page.Items.Select(ReasonCodeResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
