using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.Fulfilments;

/// <summary>Paged fulfilment list, filterable by order, warehouse and status.</summary>
public sealed record ListFulfilmentsQuery(PaginationParams Paging, Guid? OrderId,
    Guid? WarehouseId, string? Status) : IQuery<PagedResult<FulfilmentResponse>>;

public sealed class ListFulfilmentsQueryValidator : AbstractValidator<ListFulfilmentsQuery>
{
    public ListFulfilmentsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.OrderId).NotEmpty().When(x => x.OrderId.HasValue);
        RuleFor(x => x.WarehouseId).NotEmpty().When(x => x.WarehouseId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null || s is Domain.Fulfilment.Draft
                or Domain.Fulfilment.Picked or Domain.Fulfilment.Packed
                or Domain.Fulfilment.Dispatched or Domain.Fulfilment.Delivered
                or Domain.Fulfilment.Cancelled)
            .WithMessage("Status must be DRAFT, PICKED, PACKED, DISPATCHED, DELIVERED " +
                "or CANCELLED.");
    }
}

public sealed class ListFulfilmentsQueryHandler
    : IRequestHandler<ListFulfilmentsQuery, Result<PagedResult<FulfilmentResponse>>>
{
    private readonly IFulfilmentRepository _fulfilments;

    public ListFulfilmentsQueryHandler(IFulfilmentRepository fulfilments)
    {
        _fulfilments = fulfilments;
    }

    public async Task<Result<PagedResult<FulfilmentResponse>>> Handle(
        ListFulfilmentsQuery query, CancellationToken ct)
    {
        var page = await _fulfilments.ListAsync(f =>
            (!query.OrderId.HasValue || f.OrderId == query.OrderId.Value)
            && (!query.WarehouseId.HasValue || f.WarehouseId == query.WarehouseId.Value)
            && (query.Status == null || f.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<FulfilmentResponse>>.Success(
            new PagedResult<FulfilmentResponse>(
                page.Items.Select(FulfilmentResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
