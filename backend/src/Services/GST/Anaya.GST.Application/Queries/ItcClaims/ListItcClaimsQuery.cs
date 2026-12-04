using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.ItcClaims;

/// <summary>
/// Paged ITC claim list, filterable by supplier invoice and status.
/// </summary>
public sealed record ListItcClaimsQuery(PaginationParams Paging, Guid? SupplierInvoiceId,
    string? Status) : IQuery<PagedResult<ItcClaimResponse>>;

public sealed class ListItcClaimsQueryValidator : AbstractValidator<ListItcClaimsQuery>
{
    public ListItcClaimsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SupplierInvoiceId).NotEmpty().When(x => x.SupplierInvoiceId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.ItcClaim.Claimed or Domain.ItcClaim.Reversed)
            .WithMessage("Status must be CLAIMED or REVERSED.");
    }
}

public sealed class ListItcClaimsQueryHandler
    : IRequestHandler<ListItcClaimsQuery, Result<PagedResult<ItcClaimResponse>>>
{
    private readonly IItcClaimRepository _claims;

    public ListItcClaimsQueryHandler(IItcClaimRepository claims)
    {
        _claims = claims;
    }

    public async Task<Result<PagedResult<ItcClaimResponse>>> Handle(
        ListItcClaimsQuery query, CancellationToken ct)
    {
        var page = await _claims.ListAsync(c =>
            (query.SupplierInvoiceId == null
                || c.SupplierInvoiceId == query.SupplierInvoiceId)
            && (query.Status == null || c.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<ItcClaimResponse>>.Success(
            new PagedResult<ItcClaimResponse>(
                page.Items.Select(ItcClaimResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
