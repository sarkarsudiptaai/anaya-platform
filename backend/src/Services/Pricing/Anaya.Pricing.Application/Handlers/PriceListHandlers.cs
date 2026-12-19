using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Pricing.Application;

/// <summary>
/// Price-list and price-item commands and queries. Authorization is enforced
/// at the controller by Shared.Security ("perm" claims); validation runs in
/// the MediatR pipeline before this code. Handlers only: load → domain → save.
/// </summary>
public sealed class CreatePriceListHandler(IPriceListRepository lists, IPricingUnitOfWork uow)
    : IRequestHandler<CreatePriceListCommand, Result<PriceListResponse>>
{
    public async Task<Result<PriceListResponse>> Handle(CreatePriceListCommand command, CancellationToken ct)
    {
        if (await lists.ExistsAsync(p => p.Code == command.Code.Trim(), ct))
        {
            return Result<PriceListResponse>.Failure(Errors.Conflict($"Price list code '{command.Code}' already exists."));
        }

        var created = Domain.PriceList.Create(command.Code, command.Name, command.Scope, command.StoreId,
            command.Currency, command.EffectiveFrom, command.EffectiveTo);
        if (created.IsFailure) return Result<PriceListResponse>.Failure(created.Error!);

        var list = created.Value!;
        lists.Add(list);
        await uow.SaveChangesAsync(ct);
        return Result<PriceListResponse>.Success(PriceListResponse.From(list));
    }
}

public sealed class ActivatePriceListHandler(IPriceListRepository lists, IPricingUnitOfWork uow)
    : IRequestHandler<ActivatePriceListCommand, Result<PriceListResponse>>
{
    public async Task<Result<PriceListResponse>> Handle(ActivatePriceListCommand command, CancellationToken ct)
    {
        var list = await lists.GetByIdAsync(command.PriceListId, ct);
        if (list is null) return Result<PriceListResponse>.Failure(Errors.NotFound($"Price list {command.PriceListId} was not found."));
        var activated = list.Activate();
        if (activated.IsFailure) return Result<PriceListResponse>.Failure(activated.Error!);
        await uow.SaveChangesAsync(ct);
        return Result<PriceListResponse>.Success(PriceListResponse.From(list));
    }
}

public sealed class ArchivePriceListHandler(IPriceListRepository lists, IPricingUnitOfWork uow)
    : IRequestHandler<ArchivePriceListCommand, Result<PriceListResponse>>
{
    public async Task<Result<PriceListResponse>> Handle(ArchivePriceListCommand command, CancellationToken ct)
    {
        var list = await lists.GetByIdAsync(command.PriceListId, ct);
        if (list is null) return Result<PriceListResponse>.Failure(Errors.NotFound($"Price list {command.PriceListId} was not found."));
        list.Archive();
        await uow.SaveChangesAsync(ct);
        return Result<PriceListResponse>.Success(PriceListResponse.From(list));
    }
}

public sealed class SetPriceHandler(
    IPriceListRepository lists,
    IPriceListItemRepository items,
    IPriceHistoryRepository history,
    IPricingUnitOfWork uow,
    ITenantProvider tenant,
    IOutboxWriter outbox)
    : IRequestHandler<SetPriceCommand, Result<PriceListItemResponse>>
{
    public async Task<Result<PriceListItemResponse>> Handle(SetPriceCommand command, CancellationToken ct)
    {
        var list = await lists.GetByIdAsync(command.PriceListId, ct);
        if (list is null) return Result<PriceListItemResponse>.Failure(Errors.NotFound($"Price list {command.PriceListId} was not found."));

        var existing = await items.GetLatestAsync(command.PriceListId, command.SkuId, ct);
        var oldPrice = existing?.SellingPrice;
        Domain.PriceListItem item;
        if (existing is null)
        {
            var created = Domain.PriceListItem.Create(command.PriceListId, command.SkuId, command.Mrp,
                command.SellingPrice, command.ValidFrom, command.ValidTo);
            if (created.IsFailure) return Result<PriceListItemResponse>.Failure(created.Error!);
            item = created.Value!;
            items.Add(item);
        }
        else
        {
            var updated = existing.UpdatePrice(command.Mrp, command.SellingPrice, command.ValidTo);
            if (updated.IsFailure) return Result<PriceListItemResponse>.Failure(updated.Error!);
            item = existing;
        }

        var historyRow = Domain.PriceHistory.Create(command.SkuId, command.PriceListId, oldPrice,
            command.SellingPrice, command.ChangedBy, command.Reason);
        if (historyRow.IsFailure) return Result<PriceListItemResponse>.Failure(historyRow.Error!);
        history.Add(historyRow.Value!);

        await outbox.AddAsync("PriceListItem", item.Id, nameof(PricingPriceChanged),
            new PricingPriceChanged(tenant.TenantId, command.SkuId, command.PriceListId,
                oldPrice, command.SellingPrice, DateTimeOffset.UtcNow,
                command.Mrp, item.ValidFrom, item.ValidTo), ct);

        await uow.SaveChangesAsync(ct);
        return Result<PriceListItemResponse>.Success(PriceListItemResponse.From(item));
    }
}

public sealed class ListPriceListsHandler(IPriceListRepository lists)
    : IRequestHandler<ListPriceListsQuery, Result<PagedResult<PriceListResponse>>>
{
    public async Task<Result<PagedResult<PriceListResponse>>> Handle(ListPriceListsQuery query, CancellationToken ct)
    {
        var page = await lists.ListAsync(null, query.Pagination, ct);
        return Result<PagedResult<PriceListResponse>>.Success(new PagedResult<PriceListResponse>(
            page.Items.Select(PriceListResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public sealed class GetPriceListHandler(IPriceListRepository lists)
    : IRequestHandler<GetPriceListQuery, Result<PriceListResponse>>
{
    public async Task<Result<PriceListResponse>> Handle(GetPriceListQuery query, CancellationToken ct)
    {
        var list = await lists.GetByIdAsync(query.PriceListId, ct);
        if (list is null) return Result<PriceListResponse>.Failure(Errors.NotFound($"Price list {query.PriceListId} was not found."));
        return Result<PriceListResponse>.Success(PriceListResponse.From(list));
    }
}

public sealed class ListPriceListItemsHandler(IPriceListItemRepository items)
    : IRequestHandler<ListPriceListItemsQuery, Result<PagedResult<PriceListItemResponse>>>
{
    public async Task<Result<PagedResult<PriceListItemResponse>>> Handle(ListPriceListItemsQuery query, CancellationToken ct)
    {
        var page = await items.ListAsync(i => i.PriceListId == query.PriceListId, query.Pagination, ct);
        return Result<PagedResult<PriceListItemResponse>>.Success(new PagedResult<PriceListItemResponse>(
            page.Items.Select(PriceListItemResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
