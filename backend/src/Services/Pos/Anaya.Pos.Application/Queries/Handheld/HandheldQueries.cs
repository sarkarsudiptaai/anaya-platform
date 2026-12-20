using System.Text.Json;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.Handheld;

/// <summary>Task inbox for a store/device/operator (S-E6.8), store-scoped.</summary>
public sealed record ListHandheldTasksQuery(PaginationParams Pagination,
    Guid? StoreId = null, Guid? DeviceId = null, string? Status = null,
    PosActor? Actor = null) : IQuery<PagedResult<HandheldTaskResponse>>;

public sealed class ListHandheldTasksQueryHandler
    : IRequestHandler<ListHandheldTasksQuery,
        Result<PagedResult<HandheldTaskResponse>>>
{
    private readonly IHandheldTaskRepository _tasks;
    public ListHandheldTasksQueryHandler(IHandheldTaskRepository tasks) =>
        _tasks = tasks;

    public async Task<Result<PagedResult<HandheldTaskResponse>>> Handle(
        ListHandheldTasksQuery query, CancellationToken ct)
    {
        var actor = PosActor.Require(query.Actor);
        if (actor.IsFailure)
            return Result<PagedResult<HandheldTaskResponse>>.Failure(actor.Error!);
        if (query.StoreId is { } storeId)
        {
            var scope = actor.Value!.RequireStore(storeId);
            if (scope.IsFailure)
                return Result<PagedResult<HandheldTaskResponse>>.Failure(
                    scope.Error!);
        }
        var status = string.IsNullOrWhiteSpace(query.Status)
            ? null : query.Status.Trim().ToUpperInvariant();
        var page = await _tasks.ListAsync(t =>
            (query.StoreId == null || t.StoreId == query.StoreId)
            && (query.DeviceId == null || t.DeviceId == query.DeviceId
                || t.DeviceId == null)
            && (status == null || t.Status == status),
            query.Pagination, ct);
        // Store scope for unrestricted-less actors: filter to their stores.
        var items = actor.Value!.Permissions.Contains(PosActor.StoreUnrestricted)
            ? page.Items
            : page.Items.Where(t => actor.Value.CanAccessStore(t.StoreId))
                .ToList();
        return Result<PagedResult<HandheldTaskResponse>>.Success(
            new PagedResult<HandheldTaskResponse>(
                items.Select(HandheldTaskResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

public sealed record ListLabelPrintJobsQuery(PaginationParams Pagination,
    Guid? StoreId = null, string? Status = null, PosActor? Actor = null)
    : IQuery<PagedResult<LabelPrintJobResponse>>;

public sealed class ListLabelPrintJobsQueryHandler
    : IRequestHandler<ListLabelPrintJobsQuery,
        Result<PagedResult<LabelPrintJobResponse>>>
{
    private readonly ILabelPrintJobRepository _jobs;
    public ListLabelPrintJobsQueryHandler(ILabelPrintJobRepository jobs) =>
        _jobs = jobs;

    public async Task<Result<PagedResult<LabelPrintJobResponse>>> Handle(
        ListLabelPrintJobsQuery query, CancellationToken ct)
    {
        var actor = PosActor.Require(query.Actor);
        if (actor.IsFailure)
            return Result<PagedResult<LabelPrintJobResponse>>.Failure(actor.Error!);
        if (query.StoreId is { } storeId)
        {
            var scope = actor.Value!.RequireStore(storeId);
            if (scope.IsFailure)
                return Result<PagedResult<LabelPrintJobResponse>>.Failure(
                    scope.Error!);
        }
        var status = string.IsNullOrWhiteSpace(query.Status)
            ? null : query.Status.Trim().ToUpperInvariant();
        var page = await _jobs.ListAsync(j =>
            (query.StoreId == null || j.StoreId == query.StoreId)
            && (status == null || j.Status == status),
            query.Pagination, ct);
        var items = actor.Value!.Permissions.Contains(PosActor.StoreUnrestricted)
            ? page.Items
            : page.Items.Where(j => actor.Value.CanAccessStore(j.StoreId))
                .ToList();
        return Result<PagedResult<LabelPrintJobResponse>>.Success(
            new PagedResult<LabelPrintJobResponse>(
                items.Select(LabelPrintJobResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}

/// <summary>
/// Scan price-check (S-E6.6): MRP / selling price / sellability for a SKU
/// at a store from the master pack — the same server price authority the
/// till bills from (Slice 6). It starts no sale and reserves no stock.
/// Unknown SKU / no price fails loudly (manager flow), never a silent ₹0.
/// </summary>
public sealed record PriceCheckQuery(Guid SkuId, Guid StoreId,
    PosActor? Actor = null) : IQuery<PriceCheckResponse>;

public sealed class PriceCheckQueryValidator : AbstractValidator<PriceCheckQuery>
{
    public PriceCheckQueryValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.StoreId).NotEmpty();
    }
}

public sealed class PriceCheckQueryHandler
    : IRequestHandler<PriceCheckQuery, Result<PriceCheckResponse>>
{
    private readonly IMasterPackRepository? _pack;
    private readonly IStoreAssortmentRepository? _assortment;
    private readonly IStorePriceListAssignmentRepository? _assignments;

    public PriceCheckQueryHandler(IMasterPackRepository? pack = null,
        IStoreAssortmentRepository? assortment = null,
        IStorePriceListAssignmentRepository? assignments = null)
    {
        _pack = pack; _assortment = assortment; _assignments = assignments;
    }

    public async Task<Result<PriceCheckResponse>> Handle(
        PriceCheckQuery query, CancellationToken ct)
    {
        var actor = PosActor.Require(query.Actor);
        if (actor.IsFailure)
            return Result<PriceCheckResponse>.Failure(actor.Error!);
        var scope = actor.Value!.RequireStore(query.StoreId);
        if (scope.IsFailure)
            return Result<PriceCheckResponse>.Failure(scope.Error!);
        if (_pack is null)
            return Result<PriceCheckResponse>.Failure(Errors.Validation(
                "Master pack is not available for price check."));
        var skuItem = await _pack.GetSkuItemAsync(query.SkuId, ct);
        if (skuItem is null)
            return Result<PriceCheckResponse>.Failure(Errors.NotFound(
                "SKU is not in the master pack. Manager flow: check the " +
                "label, then sync masters before price-checking."));
        Guid? priceListId = null;
        if (_assignments is not null)
        {
            var row = (await _assignments.ListAsync(
                a => a.StoreId == query.StoreId,
                new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
            priceListId = row?.PriceListId;
        }
        decimal? mrp = null, selling = null;
        long packVersion = skuItem.PackVersion;
        if (priceListId is { } listId)
        {
            var priceItem = await _pack.GetPriceItemAsync(listId, query.SkuId, ct);
            if (priceItem is not null)
            {
                mrp = ReadDecimal(priceItem.Payload, "mrp");
                selling = ReadDecimal(priceItem.Payload, "sellingPrice");
                packVersion = Math.Max(packVersion, priceItem.PackVersion);
            }
        }
        var sellability = skuItem.IsSellable ? "SELLABLE" : "BLOCKED";
        if (_assortment is not null)
        {
            var row = (await _assortment.ListAsync(
                a => a.StoreId == query.StoreId && a.SkuId == query.SkuId,
                new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
            if (row is not null) sellability = row.Status;
        }
        return Result<PriceCheckResponse>.Success(new PriceCheckResponse(
            query.SkuId, query.StoreId,
            ReadString(skuItem.Payload, "skuCode"),
            ReadString(skuItem.Payload, "name"),
            ReadString(skuItem.Payload, "barcode"),
            ReadString(skuItem.Payload, "hsnCode"),
            mrp, selling, priceListId, sellability, packVersion,
            selling is null ? "NO_PACK_PRICE" : "SERVER_PACK"));
    }

    private static decimal? ReadDecimal(string payload, string property)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            return json.RootElement.TryGetProperty(property, out var value)
                && value.ValueKind == JsonValueKind.Number
                ? value.GetDecimal() : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? ReadString(string payload, string property)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            return json.RootElement.TryGetProperty(property, out var value)
                && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
        }
        catch (JsonException) { return null; }
    }
}
