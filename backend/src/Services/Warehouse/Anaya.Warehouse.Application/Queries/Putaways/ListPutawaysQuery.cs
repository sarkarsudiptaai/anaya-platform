using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.Putaways;

/// <summary>Paged putaway list, filterable by warehouse, status or GRN.</summary>
public sealed record ListPutawaysQuery(PaginationParams Paging, Guid? WarehouseId,
    string? Status, Guid? GrnId) : IQuery<PagedResult<PutawayResponse>>;

public sealed class ListPutawaysQueryValidator : AbstractValidator<ListPutawaysQuery>
{
    public ListPutawaysQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.WarehouseId).NotEmpty().When(x => x.WarehouseId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Putaway.Draft or Domain.Putaway.InProgress
                or Domain.Putaway.Completed)
            .WithMessage("Status must be DRAFT, IN_PROGRESS or COMPLETED.")
            .When(x => x.Status is not null);
        RuleFor(x => x.GrnId).NotEmpty().When(x => x.GrnId.HasValue);
    }
}

public sealed class ListPutawaysQueryHandler
    : IRequestHandler<ListPutawaysQuery, Result<PagedResult<PutawayResponse>>>
{
    private readonly IPutawayRepository _putaways;

    public ListPutawaysQueryHandler(IPutawayRepository putaways)
    {
        _putaways = putaways;
    }

    public async Task<Result<PagedResult<PutawayResponse>>> Handle(ListPutawaysQuery query,
        CancellationToken ct)
    {
        var page = await _putaways.ListAsync(p =>
            (!query.WarehouseId.HasValue || p.WarehouseId == query.WarehouseId.Value)
            && (query.Status == null || p.Status == query.Status)
            && (!query.GrnId.HasValue || p.GrnId == query.GrnId.Value),
            query.Paging, ct);
        return Result<PagedResult<PutawayResponse>>.Success(new PagedResult<PutawayResponse>(
            page.Items.Select(PutawayResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
