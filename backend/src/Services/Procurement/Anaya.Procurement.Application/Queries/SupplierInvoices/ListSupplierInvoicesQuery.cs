using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Queries.SupplierInvoices;

/// <summary>Paged supplier-invoice list.</summary>
public sealed record ListSupplierInvoicesQuery(PaginationParams Paging, Guid? SupplierId, Guid? PurchaseOrderId,
    string? Status, string? Search) : IQuery<PagedResult<SupplierInvoiceResponse>>;

public sealed class ListSupplierInvoicesQueryValidator : AbstractValidator<ListSupplierInvoicesQuery>
{
    public ListSupplierInvoicesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SupplierId).NotEmpty().When(x => x.SupplierId.HasValue);
        RuleFor(x => x.PurchaseOrderId).NotEmpty().When(x => x.PurchaseOrderId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.SupplierInvoice.Received or Domain.SupplierInvoice.Matched
                or Domain.SupplierInvoice.Mismatched or Domain.SupplierInvoice.Approved
                or Domain.SupplierInvoice.Paid)
            .WithMessage("Status must be RECEIVED, MATCHED, MISMATCHED, APPROVED or PAID.")
            .When(x => x.Status is not null);
        RuleFor(x => x.Search).MaximumLength(200).When(x => x.Search is not null);
    }
}

public sealed class ListSupplierInvoicesQueryHandler : IRequestHandler<ListSupplierInvoicesQuery, Result<PagedResult<SupplierInvoiceResponse>>>
{
    private readonly ISupplierInvoiceRepository _invoices;

    public ListSupplierInvoicesQueryHandler(ISupplierInvoiceRepository invoices)
    {
        _invoices = invoices;
    }

    public async Task<Result<PagedResult<SupplierInvoiceResponse>>> Handle(ListSupplierInvoicesQuery query, CancellationToken ct)
    {
        var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim().ToLowerInvariant();
        var page = await _invoices.ListAsync(i =>
            (!query.SupplierId.HasValue || i.SupplierId == query.SupplierId.Value)
            && (!query.PurchaseOrderId.HasValue || i.PoId == query.PurchaseOrderId.Value)
            && (query.Status == null || i.Status == query.Status)
            && (search == null || i.InvoiceNumber.ToLower().Contains(search)),
            query.Paging, ct);
        return Result<PagedResult<SupplierInvoiceResponse>>.Success(new PagedResult<SupplierInvoiceResponse>(
            page.Items.Select(SupplierInvoiceResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
