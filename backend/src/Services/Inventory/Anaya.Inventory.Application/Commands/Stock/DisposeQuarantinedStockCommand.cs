using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Stock;

/// <summary>
/// Quarantined stock fails inspection and is disposed of: the hold lifts, the
/// stock leaves physically (ledger OUT row, document type QUARANTINE_DISPOSAL),
/// and <c>InventoryQuarantineReleased</c> is emitted. The reason code must name
/// an existing row in reason_codes.
/// </summary>
public sealed record DisposeQuarantinedStockCommand(DisposeQuarantinedStockRequest Request)
    : ICommand<StockBalanceResponse>;

public sealed class DisposeQuarantinedStockCommandValidator : AbstractValidator<DisposeQuarantinedStockCommand>
{
    public DisposeQuarantinedStockCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
        RuleFor(x => x.Request.ReasonCode).NotEmpty();
    }
}

public sealed class DisposeQuarantinedStockCommandHandler : IRequestHandler<DisposeQuarantinedStockCommand, Result<StockBalanceResponse>>
{
    private readonly IReasonCodeRepository _reasonCodes;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public DisposeQuarantinedStockCommandHandler(IReasonCodeRepository reasonCodes,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _reasonCodes = reasonCodes;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<StockBalanceResponse>> Handle(DisposeQuarantinedStockCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (!await _reasonCodes.ExistsAsync(r => r.Code == request.ReasonCode, ct))
        {
            return Result<StockBalanceResponse>.Failure(Errors.Validation(
                $"ReasonCode {request.ReasonCode} does not exist."));
        }

        var balance = await _posting.GetOrCreateBalanceAsync(request.SkuId, request.StoreId, ct);
        if (balance.IsFailure)
        {
            return Result<StockBalanceResponse>.Failure(balance.Error!);
        }

        var disposed = balance.Value!.DisposeQuarantined(request.Qty);
        if (disposed.IsFailure)
        {
            return Result<StockBalanceResponse>.Failure(disposed.Error!);
        }

        // The balance move already happened above; this only writes the audit row.
        var outRow = await _posting.PostLedgerOnlyAsync(request.SkuId, request.StoreId,
            "QUARANTINE_DISPOSAL", Guid.NewGuid(), null, Domain.InventoryLedger.Out,
            request.Qty, null, null, null);
        if (outRow.IsFailure)
        {
            return Result<StockBalanceResponse>.Failure(outRow.Error!);
        }

        await _outbox.AddAsync("StockBalance", balance.Value!.Id, nameof(InventoryQuarantineReleased),
            new InventoryQuarantineReleased(_tenant.TenantId, request.SkuId, request.StoreId,
                request.Qty, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockBalanceResponse>.Success(StockBalanceResponse.From(balance.Value!));
    }
}
