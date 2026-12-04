using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.SubcontractOrders;

/// <summary>Paged subcontract orders, filterable by subcontractor, work order or status.</summary>
public sealed record ListSubcontractOrdersQuery(PaginationParams Paging, Guid? SubcontractorId,
    Guid? WoId, string? Status) : IQuery<PagedResult<SubcontractOrderResponse>>;

public sealed class ListSubcontractOrdersQueryValidator : AbstractValidator<ListSubcontractOrdersQuery>
{
    public ListSubcontractOrdersQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SubcontractorId).NotEmpty().When(x => x.SubcontractorId.HasValue);
        RuleFor(x => x.WoId).NotEmpty().When(x => x.WoId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.SubcontractOrder.Draft or Domain.SubcontractOrder.Sent
                or Domain.SubcontractOrder.Received or Domain.SubcontractOrder.Closed
                or Domain.SubcontractOrder.Cancelled)
            .WithMessage("Status must be DRAFT, SENT, RECEIVED, CLOSED or CANCELLED.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListSubcontractOrdersQueryHandler : IRequestHandler<ListSubcontractOrdersQuery, Result<PagedResult<SubcontractOrderResponse>>>
{
    private readonly ISubcontractOrderRepository _orders;

    public ListSubcontractOrdersQueryHandler(ISubcontractOrderRepository orders)
    {
        _orders = orders;
    }

    public async Task<Result<PagedResult<SubcontractOrderResponse>>> Handle(ListSubcontractOrdersQuery query, CancellationToken ct)
    {
        var page = await _orders.ListAsync(o =>
            (!query.SubcontractorId.HasValue || o.SubcontractorId == query.SubcontractorId.Value)
            && (!query.WoId.HasValue || o.WoId == query.WoId.Value)
            && (query.Status == null || o.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<SubcontractOrderResponse>>.Success(new PagedResult<SubcontractOrderResponse>(
            page.Items.Select(SubcontractOrderResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
