using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Stock;

/// <summary>
/// Holds stock aside for inspection (returned or damaged goods): the balance's
/// quarantined bucket grows, available stock falls by the same amount, and
/// <c>InventoryStockQuarantined</c> is emitted. Quarantine is a hold, not a
/// movement — no ledger row is written. The reason code, when given, must name
/// an existing row in reason_codes.
/// </summary>
public sealed record QuarantineStockCommand(QuarantineStockRequest Request) : ICommand<StockBalanceResponse>;

public sealed class QuarantineStockCommandValidator : AbstractValidator<QuarantineStockCommand>
{
    public QuarantineStockCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
    }
}

public sealed class QuarantineStockCommandHandler : IRequestHandler<QuarantineStockCommand, Result<StockBalanceResponse>>
{
    private readonly IReasonCodeRepository _reasonCodes;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public QuarantineStockCommandHandler(IReasonCodeRepository reasonCodes, StockPostingService posting,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _reasonCodes = reasonCodes;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<StockBalanceResponse>> Handle(QuarantineStockCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (!string.IsNullOrWhiteSpace(request.ReasonCode)
            && !await _reasonCodes.ExistsAsync(r => r.Code == request.ReasonCode, ct))
        {
            return Result<StockBalanceResponse>.Failure(Errors.Validation(
                $"ReasonCode {request.ReasonCode} does not exist."));
        }

        var balance = await _posting.GetOrCreateBalanceAsync(request.SkuId, request.StoreId, ct);
        if (balance.IsFailure)
        {
            return Result<StockBalanceResponse>.Failure(balance.Error!);
        }

        var quarantined = balance.Value!.Quarantine(request.Qty);
        if (quarantined.IsFailure)
        {
            return Result<StockBalanceResponse>.Failure(quarantined.Error!);
        }

        await _outbox.AddAsync("StockBalance", balance.Value!.Id, nameof(InventoryStockQuarantined),
            new InventoryStockQuarantined(_tenant.TenantId, request.SkuId, request.StoreId,
                request.Qty, request.ReasonCode, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockBalanceResponse>.Success(StockBalanceResponse.From(balance.Value!));
    }
}
