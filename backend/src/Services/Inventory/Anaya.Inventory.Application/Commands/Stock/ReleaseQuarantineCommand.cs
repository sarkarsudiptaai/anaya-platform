using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Stock;

/// <summary>
/// Inspected quarantined stock passes and returns to available stock. The hold
/// lifts, nothing moves physically, and <c>InventoryQuarantineReleased</c> is
/// emitted. No ledger row: quarantine never wrote one.
/// </summary>
public sealed record ReleaseQuarantineCommand(ReleaseQuarantineRequest Request) : ICommand<StockBalanceResponse>;

public sealed class ReleaseQuarantineCommandValidator : AbstractValidator<ReleaseQuarantineCommand>
{
    public ReleaseQuarantineCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
    }
}

public sealed class ReleaseQuarantineCommandHandler : IRequestHandler<ReleaseQuarantineCommand, Result<StockBalanceResponse>>
{
    private readonly IStockBalanceRepository _balances;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ReleaseQuarantineCommandHandler(IStockBalanceRepository balances,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _balances = balances;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<StockBalanceResponse>> Handle(ReleaseQuarantineCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var balance = await _balances.GetBySkuStoreAsync(request.SkuId, request.StoreId, ct);
        if (balance is null)
        {
            return Result<StockBalanceResponse>.Failure(Errors.NotFound("StockBalance"));
        }

        var released = balance.ReleaseQuarantined(request.Qty);
        if (released.IsFailure)
        {
            return Result<StockBalanceResponse>.Failure(released.Error!);
        }

        await _outbox.AddAsync("StockBalance", balance.Id, nameof(InventoryQuarantineReleased),
            new InventoryQuarantineReleased(_tenant.TenantId, request.SkuId, request.StoreId,
                request.Qty, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<StockBalanceResponse>.Success(StockBalanceResponse.From(balance));
    }
}
