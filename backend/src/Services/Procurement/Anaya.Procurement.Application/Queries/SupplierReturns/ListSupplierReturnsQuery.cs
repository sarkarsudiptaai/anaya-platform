using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.SupplierReturns;

/// <summary>Paged supplier-return list.</summary>
public sealed record ListSupplierReturnsQuery(PaginationParams Paging, Guid? GoodsReceiptId,
    string? Status) : IQuery<PagedResult<SupplierReturnResponse>>;

public sealed class ListSupplierReturnsQueryValidator : AbstractValidator<ListSupplierReturnsQuery>
{
    public ListSupplierReturnsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.GoodsReceiptId).NotEmpty().When(x => x.GoodsReceiptId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.SupplierReturn.Draft or Domain.SupplierReturn.Approved
                or Domain.SupplierReturn.Completed)
            .WithMessage("Status must be DRAFT, APPROVED or COMPLETED.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListSupplierReturnsQueryHandler : IRequestHandler<ListSupplierReturnsQuery, Result<PagedResult<SupplierReturnResponse>>>
{
    private readonly ISupplierReturnRepository _returns;

    public ListSupplierReturnsQueryHandler(ISupplierReturnRepository returns)
    {
        _returns = returns;
    }

    public async Task<Result<PagedResult<SupplierReturnResponse>>> Handle(ListSupplierReturnsQuery query, CancellationToken ct)
    {
        var page = await _returns.ListAsync(r =>
            (!query.GoodsReceiptId.HasValue || r.GrnId == query.GoodsReceiptId.Value)
            && (query.Status == null || r.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<SupplierReturnResponse>>.Success(new PagedResult<SupplierReturnResponse>(
            page.Items.Select(SupplierReturnResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
