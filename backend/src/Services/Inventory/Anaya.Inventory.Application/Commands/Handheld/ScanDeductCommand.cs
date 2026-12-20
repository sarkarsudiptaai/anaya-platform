using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Handheld;

/// <summary>
/// Scan-to-register stock deduction with governed availability (Slice 7,
/// S-E6.9 — Babi's "deduct from store while registering product"): the
/// scan registers the product AND deducts it from the store in one
/// atomic posting against ATP (Physical − Reserved − Allocated −
/// Quarantined). Two tills/handhelds racing for the last unit online:
/// the first posting wins, the second fails loudly with the available
/// quantity — negative stock is disallowed (Gate G1), holds are never
/// broken. Idempotent by key: a retried scan returns the original
/// outcome and never deducts twice. Offline scans queue as SCAN_DEDUCT
/// ingestion documents and post through the consumer on sync; an
/// oversell there becomes an exception, not negative stock.
/// Policy adopted (reversible): online channels deduct atomically at
/// register/sale; no scan-time reservation is created (matches L1
/// direct-post for POS).
/// </summary>
public sealed record ScanDeductCommand(ScanDeductRequest Request)
    : ICommand<ScanDeductResponse>;

public sealed class ScanDeductCommandValidator
    : AbstractValidator<ScanDeductCommand>
{
    public ScanDeductCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
        RuleFor(x => x.Request.IdempotencyKey).NotEmpty().MaximumLength(128);
    }
}

public sealed class ScanDeductCommandHandler
    : IRequestHandler<ScanDeductCommand, Result<ScanDeductResponse>>
{
    public const string DocumentType = "HANDHELD_REGISTER";

    private readonly IInventoryLedgerRepository _ledger;
    private readonly IStockBalanceRepository _balances;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;

    public ScanDeductCommandHandler(IInventoryLedgerRepository ledger,
        IStockBalanceRepository balances, StockPostingService posting,
        IUnitOfWork uow)
    {
        _ledger = ledger; _balances = balances; _posting = posting;
        _uow = uow;
    }

    public async Task<Result<ScanDeductResponse>> Handle(
        ScanDeductCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;
        // Idempotent replay: same key already posted → original outcome.
        var prior = (await _ledger.ListAsync(
            l => l.IdempotencyKey == request.IdempotencyKey
                && l.DocumentType == DocumentType,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        var balance = await _balances.GetBySkuStoreAsync(
            request.SkuId, request.StoreId, ct);
        if (prior is not null)
        {
            return Result<ScanDeductResponse>.Success(new ScanDeductResponse(
                request.SkuId, request.StoreId, prior.Qty,
                balance?.PhysicalQty ?? 0m, balance?.Available() ?? 0m,
                WasReplay: true, DocumentType));
        }
        var available = balance?.Available() ?? 0m;
        if (request.Qty > available)
        {
            return Result<ScanDeductResponse>.Failure(Errors.Conflict(
                $"Cannot register/deduct {request.Qty}: only {available} " +
                $"is available at this store (governed availability — " +
                "reserved/allocated/quarantined stock is not taken, and " +
                "negative stock is disallowed)."));
        }
        var documentId = Guid.NewGuid();
        var row = await _posting.PostOutAsync(request.SkuId, request.StoreId,
            DocumentType, documentId, request.Reference, request.Qty, null,
            request.BatchId, request.IdempotencyKey, ct);
        if (row.IsFailure)
            return Result<ScanDeductResponse>.Failure(row.Error!);
        await _uow.SaveChangesAsync(ct);
        var after = await _balances.GetBySkuStoreAsync(
            request.SkuId, request.StoreId, ct);
        return Result<ScanDeductResponse>.Success(new ScanDeductResponse(
            request.SkuId, request.StoreId, request.Qty,
            after?.PhysicalQty ?? 0m, after?.Available() ?? 0m,
            WasReplay: false, DocumentType));
    }
}

/// <summary>Recount queue for a count (S-E6.4): lines whose variance is
/// beyond tolerance (adopted default: max(2 units, 5% of system qty),
/// reversible) need a recount before posting is trusted.</summary>
public sealed record ListRecountQueueQuery(Guid CycleCountId)
    : IQuery<IReadOnlyList<RecountLineResponse>>;

public sealed class ListRecountQueueQueryValidator
    : AbstractValidator<ListRecountQueueQuery>
{
    public ListRecountQueueQueryValidator() =>
        RuleFor(x => x.CycleCountId).NotEmpty();
}

public sealed class ListRecountQueueQueryHandler
    : IRequestHandler<ListRecountQueueQuery,
        Result<IReadOnlyList<RecountLineResponse>>>
{
    private readonly ICycleCountLineRepository _lines;
    public ListRecountQueueQueryHandler(ICycleCountLineRepository lines) =>
        _lines = lines;

    public static decimal ToleranceFor(decimal systemQty) =>
        Math.Max(2m, Math.Round(systemQty * 0.05m, 4));

    public async Task<Result<IReadOnlyList<RecountLineResponse>>> Handle(
        ListRecountQueueQuery query, CancellationToken ct)
    {
        var all = new List<Domain.CycleCountLine>();
        var page = 1;
        while (true)
        {
            var result = await _lines.ListAsync(
                l => l.CycleCountId == query.CycleCountId,
                new PaginationParams(page, 100), ct);
            all.AddRange(result.Items);
            if (all.Count >= result.Total || result.Items.Count == 0) break;
            page++;
        }
        var queue = all
            .Select(l => new
            {
                Line = l,
                Variance = l.CountedQty - l.SystemQty,
                Tolerance = ToleranceFor(l.SystemQty),
            })
            .Where(x => Math.Abs(x.Variance) > x.Tolerance)
            .Select(x => new RecountLineResponse(query.CycleCountId,
                x.Line.Id, x.Line.SkuId, x.Line.CountedQty, x.Variance,
                x.Tolerance))
            .ToList();
        return Result<IReadOnlyList<RecountLineResponse>>.Success(queue);
    }
}
