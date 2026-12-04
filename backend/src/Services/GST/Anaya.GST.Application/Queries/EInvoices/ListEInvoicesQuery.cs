using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.EInvoices;

/// <summary>
/// Paged e-invoice list, filterable by sales invoice and status.
/// </summary>
public sealed record ListEInvoicesQuery(PaginationParams Paging, Guid? InvoiceId,
    string? Status) : IQuery<PagedResult<EInvoiceResponse>>;

public sealed class ListEInvoicesQueryValidator : AbstractValidator<ListEInvoicesQuery>
{
    public ListEInvoicesQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.InvoiceId).NotEmpty().When(x => x.InvoiceId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.EInvoice.Generated or Domain.EInvoice.Cancelled)
            .WithMessage("Status must be GENERATED or CANCELLED.");
    }
}

public sealed class ListEInvoicesQueryHandler
    : IRequestHandler<ListEInvoicesQuery, Result<PagedResult<EInvoiceResponse>>>
{
    private readonly IEInvoiceRepository _invoices;

    public ListEInvoicesQueryHandler(IEInvoiceRepository invoices)
    {
        _invoices = invoices;
    }

    public async Task<Result<PagedResult<EInvoiceResponse>>> Handle(
        ListEInvoicesQuery query, CancellationToken ct)
    {
        var page = await _invoices.ListAsync(i =>
            (query.InvoiceId == null || i.InvoiceId == query.InvoiceId)
            && (query.Status == null || i.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<EInvoiceResponse>>.Success(
            new PagedResult<EInvoiceResponse>(
                page.Items.Select(EInvoiceResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
