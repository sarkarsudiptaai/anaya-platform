using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.Picks;

/// <summary>Paged pick list, filterable by warehouse, status, order or picker.</summary>
public sealed record ListPicksQuery(PaginationParams Paging, Guid? WarehouseId, string? Status,
    Guid? OrderId, Guid? Picker) : IQuery<PagedResult<PickResponse>>;

public sealed class ListPicksQueryValidator : AbstractValidator<ListPicksQuery>
{
    public ListPicksQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.WarehouseId).NotEmpty().When(x => x.WarehouseId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Pick.Draft or Domain.Pick.InProgress
                or Domain.Pick.Completed or Domain.Pick.Cancelled)
            .WithMessage("Status must be DRAFT, IN_PROGRESS, COMPLETED or CANCELLED.")
            .When(x => x.Status is not null);
        RuleFor(x => x.OrderId).NotEmpty().When(x => x.OrderId.HasValue);
        RuleFor(x => x.Picker).NotEmpty().When(x => x.Picker.HasValue);
    }
}

public sealed class ListPicksQueryHandler
    : IRequestHandler<ListPicksQuery, Result<PagedResult<PickResponse>>>
{
    private readonly IPickRepository _picks;

    public ListPicksQueryHandler(IPickRepository picks)
    {
        _picks = picks;
    }

    public async Task<Result<PagedResult<PickResponse>>> Handle(ListPicksQuery query,
        CancellationToken ct)
    {
        var page = await _picks.ListAsync(p =>
            (!query.WarehouseId.HasValue || p.WarehouseId == query.WarehouseId.Value)
            && (query.Status == null || p.Status == query.Status)
            && (!query.OrderId.HasValue || p.OrderId == query.OrderId.Value)
            && (!query.Picker.HasValue || p.Picker == query.Picker.Value),
            query.Paging, ct);
        return Result<PagedResult<PickResponse>>.Success(new PagedResult<PickResponse>(
            page.Items.Select(PickResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
