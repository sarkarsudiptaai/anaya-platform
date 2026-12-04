using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Pricing.Application;

/// <summary>
/// Approval flow for margin-sensitive price changes (R4 A06): DRAFT →
/// PENDING_APPROVAL → APPROVED → APPLIED, or REJECTED. Approval uses
/// pricing.write — there is no separate pricing.approve permission in
/// Identity's PermissionCatalog.
/// </summary>
public sealed class RequestPriceChangeHandler(IPriceChangeRequestRepository requests, IPricingUnitOfWork uow)
    : IRequestHandler<RequestPriceChangeCommand, Result<PriceChangeRequestResponse>>
{
    public async Task<Result<PriceChangeRequestResponse>> Handle(RequestPriceChangeCommand command, CancellationToken ct)
    {
        var request = Domain.PriceChangeRequest.Create(command.SkuId, null, command.NewPrice,
            command.Reason, command.RequestedBy, command.MarginCheckPassed);
        if (request.IsFailure) return Result<PriceChangeRequestResponse>.Failure(request.Error!);
        var submitted = request.Value!.Submit();
        if (submitted.IsFailure) return Result<PriceChangeRequestResponse>.Failure(submitted.Error!);
        requests.Add(request.Value!);
        await uow.SaveChangesAsync(ct);
        return Result<PriceChangeRequestResponse>.Success(PriceChangeRequestResponse.From(request.Value!));
    }
}

public sealed class ApprovePriceChangeHandler(
    IPriceChangeRequestRepository requests, IPricingUnitOfWork uow, ITenantProvider tenant, IOutboxWriter outbox)
    : IRequestHandler<ApprovePriceChangeCommand, Result<PriceChangeRequestResponse>>
{
    public async Task<Result<PriceChangeRequestResponse>> Handle(ApprovePriceChangeCommand command, CancellationToken ct)
    {
        var request = await requests.GetByIdAsync(command.RequestId, ct);
        if (request is null) return Result<PriceChangeRequestResponse>.Failure(Errors.NotFound($"Price change request {command.RequestId} was not found."));
        var approved = request.Approve(command.ApproverId, command.MarginCheckPassed);
        if (approved.IsFailure) return Result<PriceChangeRequestResponse>.Failure(approved.Error!);
        await outbox.AddAsync("PriceChangeRequest", request.Id, nameof(PricingPriceChangeApproved),
            new PricingPriceChangeApproved(tenant.TenantId, request.Id, request.SkuId,
                request.NewPrice, command.ApproverId, DateTimeOffset.UtcNow), ct);
        await uow.SaveChangesAsync(ct);
        return Result<PriceChangeRequestResponse>.Success(PriceChangeRequestResponse.From(request));
    }
}

public sealed class RejectPriceChangeHandler(IPriceChangeRequestRepository requests, IPricingUnitOfWork uow)
    : IRequestHandler<RejectPriceChangeCommand, Result<PriceChangeRequestResponse>>
{
    public async Task<Result<PriceChangeRequestResponse>> Handle(RejectPriceChangeCommand command, CancellationToken ct)
    {
        var request = await requests.GetByIdAsync(command.RequestId, ct);
        if (request is null) return Result<PriceChangeRequestResponse>.Failure(Errors.NotFound($"Price change request {command.RequestId} was not found."));
        var rejected = request.Reject();
        if (rejected.IsFailure) return Result<PriceChangeRequestResponse>.Failure(rejected.Error!);
        await uow.SaveChangesAsync(ct);
        return Result<PriceChangeRequestResponse>.Success(PriceChangeRequestResponse.From(request));
    }
}

public sealed class ApplyPriceChangeHandler(
    IPriceChangeRequestRepository requests,
    IPriceListRepository lists,
    IPriceListItemRepository items,
    IPriceHistoryRepository history,
    IPricingUnitOfWork uow,
    ITenantProvider tenant,
    IOutboxWriter outbox)
    : IRequestHandler<ApplyPriceChangeCommand, Result<PriceChangeRequestResponse>>
{
    public async Task<Result<PriceChangeRequestResponse>> Handle(ApplyPriceChangeCommand command, CancellationToken ct)
    {
        var request = await requests.GetByIdAsync(command.RequestId, ct);
        if (request is null) return Result<PriceChangeRequestResponse>.Failure(Errors.NotFound($"Price change request {command.RequestId} was not found."));

        var list = await lists.GetByIdAsync(command.PriceListId, ct);
        if (list is null) return Result<PriceChangeRequestResponse>.Failure(Errors.NotFound($"Price list {command.PriceListId} was not found."));

        var existing = await items.GetLatestAsync(command.PriceListId, request.SkuId, ct);
        var oldPrice = existing?.SellingPrice;

        var item = existing;
        if (item is null)
        {
            var created = Domain.PriceListItem.Create(command.PriceListId, request.SkuId, null,
                request.NewPrice, DateOnly.FromDateTime(DateTime.UtcNow), null);
            if (created.IsFailure) return Result<PriceChangeRequestResponse>.Failure(created.Error!);
            item = created.Value!;
            items.Add(item);
        }
        else
        {
            var updated = item.UpdatePrice(null, request.NewPrice, null);
            if (updated.IsFailure) return Result<PriceChangeRequestResponse>.Failure(updated.Error!);
        }

        var historyRow = Domain.PriceHistory.Create(request.SkuId, command.PriceListId, oldPrice,
            request.NewPrice, command.ChangedBy, request.Reason);
        if (historyRow.IsFailure) return Result<PriceChangeRequestResponse>.Failure(historyRow.Error!);
        history.Add(historyRow.Value!);

        var applied = request.Apply();
        if (applied.IsFailure) return Result<PriceChangeRequestResponse>.Failure(applied.Error!);

        await outbox.AddAsync("PriceListItem", item.Id, nameof(PricingPriceChanged),
            new PricingPriceChanged(tenant.TenantId, request.SkuId, command.PriceListId,
                oldPrice, request.NewPrice, DateTimeOffset.UtcNow), ct);

        await uow.SaveChangesAsync(ct);
        return Result<PriceChangeRequestResponse>.Success(PriceChangeRequestResponse.From(request));
    }
}

public sealed class GetPriceChangeRequestHandler(IPriceChangeRequestRepository requests)
    : IRequestHandler<GetPriceChangeRequestQuery, Result<PriceChangeRequestResponse>>
{
    public async Task<Result<PriceChangeRequestResponse>> Handle(GetPriceChangeRequestQuery query, CancellationToken ct)
    {
        var request = await requests.GetByIdAsync(query.RequestId, ct);
        if (request is null) return Result<PriceChangeRequestResponse>.Failure(Errors.NotFound($"Price change request {query.RequestId} was not found."));
        return Result<PriceChangeRequestResponse>.Success(PriceChangeRequestResponse.From(request));
    }
}

public sealed class ListPendingPriceChangesHandler(IPriceChangeRequestRepository requests)
    : IRequestHandler<ListPendingPriceChangesQuery, Result<PagedResult<PriceChangeRequestResponse>>>
{
    public async Task<Result<PagedResult<PriceChangeRequestResponse>>> Handle(ListPendingPriceChangesQuery query, CancellationToken ct)
    {
        var page = await requests.ListAsync(r => r.Status == "PENDING_APPROVAL", query.Pagination, ct);
        return Result<PagedResult<PriceChangeRequestResponse>>.Success(new PagedResult<PriceChangeRequestResponse>(
            page.Items.Select(PriceChangeRequestResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public sealed class ListPriceHistoryHandler(IPriceHistoryRepository history)
    : IRequestHandler<ListPriceHistoryQuery, Result<PagedResult<PriceHistoryResponse>>>
{
    public async Task<Result<PagedResult<PriceHistoryResponse>>> Handle(ListPriceHistoryQuery query, CancellationToken ct)
    {
        var page = await history.ListAsync(h => h.SkuId == query.SkuId, query.Pagination, ct);
        return Result<PagedResult<PriceHistoryResponse>>.Success(new PagedResult<PriceHistoryResponse>(
            page.Items.Select(PriceHistoryResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
