using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.StockTransfers;

/// <summary>
/// Dispatches a DRAFT transfer: the stock leaves the source store. Requires
/// at least one line — an empty transfer cannot be dispatched. Emits
/// <c>WarehouseStockTransferDispatched</c> carrying the sent lines
/// (SkuId/Qty, integration pass §8 L12) so Inventory posts the stock out of
/// the source store. Dispatch moves no stock by itself — Inventory owns
/// quantities; this records the physical handover and names what left.
/// </summary>
public sealed record DispatchScanLine(Guid SkuId, decimal Qty);

/// <summary>ScannedLines (Slice 7, S-E6.5): when the dispatch is
/// scan-verified, the scanned manifest must match the transfer lines
/// exactly — dispatch only against the manifest. Null = legacy
/// unscanned dispatch (still allowed, recorded as such by absence).</summary>
public sealed record DispatchStockTransferCommand(Guid TransferId,
    IReadOnlyList<DispatchScanLine>? ScannedLines = null)
    : ICommand<StockTransferResponse>;

public sealed class DispatchStockTransferCommandValidator
    : AbstractValidator<DispatchStockTransferCommand>
{
    public DispatchStockTransferCommandValidator()
    {
        RuleFor(x => x.TransferId).NotEmpty();
    }
}

public sealed class DispatchStockTransferCommandHandler
    : IRequestHandler<DispatchStockTransferCommand, Result<StockTransferResponse>>
{
    private readonly IStockTransferRepository _transfers;
    private readonly IStockTransferLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public DispatchStockTransferCommandHandler(IStockTransferRepository transfers,
        IStockTransferLineRepository lines, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _transfers = transfers;
        _lines = lines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<StockTransferResponse>> Handle(DispatchStockTransferCommand cmd,
        CancellationToken ct)
    {
        var transfer = await _transfers.GetByIdAsync(cmd.TransferId, ct);
        if (transfer is null)
        {
            return Result<StockTransferResponse>.Failure(Errors.NotFound("StockTransfer"));
        }

        // The event carries every sent line, so load them all — ListAsync
        // pages at 100 rows max, and emitting a truncated page would post
        // only part of the transfer out of the source store.
        var lines = new List<Domain.StockTransferLine>();
        var page = 1;
        while (true)
        {
            var result = await _lines.ListAsync(l => l.TransferId == cmd.TransferId,
                new PaginationParams(page, 100), ct);
            lines.AddRange(result.Items);
            if (lines.Count >= result.Total || result.Items.Count == 0)
            {
                break;
            }

            page++;
        }

        if (lines.Count == 0)
        {
            return Result<StockTransferResponse>.Failure(Errors.Validation(
                "A transfer with no lines cannot be dispatched."));
        }

        if (cmd.ScannedLines is not null)
        {
            var expected = lines.GroupBy(l => l.SkuId)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.Qty));
            var scanned = cmd.ScannedLines.GroupBy(l => l.SkuId)
                .ToDictionary(g => g.Key, g => g.Sum(l => l.Qty));
            var mismatch = expected
                .Where(kv => !scanned.TryGetValue(kv.Key, out var qty)
                    || qty != kv.Value)
                .Select(kv => kv.Key)
                .Concat(scanned.Keys.Where(k => !expected.ContainsKey(k)))
                .Distinct().ToList();
            if (mismatch.Count > 0)
            {
                return Result<StockTransferResponse>.Failure(Errors.Conflict(
                    "Dispatch scan does not match the transfer manifest " +
                    $"for SKU(s) {string.Join(", ", mismatch)}. Scan every " +
                    "carton on the manifest — nothing dispatched."));
            }
        }

        var dispatched = transfer.Dispatch();
        if (dispatched.IsFailure)
        {
            return Result<StockTransferResponse>.Failure(dispatched.Error!);
        }

        await _outbox.AddAsync("StockTransfer", transfer.Id,
            nameof(WarehouseStockTransferDispatched),
            new WarehouseStockTransferDispatched(_tenant.TenantId, transfer.Id,
                transfer.TransferNumber, transfer.FromStoreId, transfer.ToStoreId,
                lines.Select(l => new WarehouseStockTransferDispatchedLineItem(
                    l.SkuId, l.Qty)).ToList(),
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockTransferResponse>.Success(StockTransferResponse.From(transfer));
    }
}
