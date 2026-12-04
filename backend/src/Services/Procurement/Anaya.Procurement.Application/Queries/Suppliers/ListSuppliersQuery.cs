using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.Suppliers;

/// <summary>Paged supplier list, optionally filtered by code/name search and by status.</summary>
public sealed record ListSuppliersQuery(PaginationParams Paging, string? Search, string? Status)
    : IQuery<PagedResult<SupplierResponse>>;

public sealed class ListSuppliersQueryValidator : AbstractValidator<ListSuppliersQuery>
{
    public ListSuppliersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Search).MaximumLength(200).When(x => x.Search is not null);
        RuleFor(x => x.Status).Must(s => s is null or Domain.Supplier.Active or Domain.Supplier.Inactive)
            .WithMessage("Status must be ACTIVE or INACTIVE.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListSuppliersQueryHandler : IRequestHandler<ListSuppliersQuery, Result<PagedResult<SupplierResponse>>>
{
    private readonly ISupplierRepository _suppliers;

    public ListSuppliersQueryHandler(ISupplierRepository suppliers)
    {
        _suppliers = suppliers;
    }

    public async Task<Result<PagedResult<SupplierResponse>>> Handle(ListSuppliersQuery query, CancellationToken ct)
    {
        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim().ToLowerInvariant();
        var page = await _suppliers.ListAsync(s =>
            (query.Status == null || s.Status == query.Status)
            && (search == null || s.Code.ToLower().Contains(search) || s.Name.ToLower().Contains(search)),
            query.Paging, ct);
        return Result<PagedResult<SupplierResponse>>.Success(new PagedResult<SupplierResponse>(
            page.Items.Select(SupplierResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
