using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Commands.Sales;

/// <summary>
/// Adds a line to a DRAFT sale and re-derives the sale totals. Slice 6
/// money authority (S-E2.3/S-E2.4/S-E2.5): online, the server resolves
/// price from the store's effective price list and GST from the SKU's
/// HSN master (master pack); client UnitPrice/TaxRate are recorded as
/// claims, never billed. Unknown price/HSN fails loudly — no silent
/// 0% GST. Manager override (approver token + reason) is the only way
/// past, and is audited. Discount needs a reason code and is capped for
/// cashiers (config); above the cap a manager approves. The resolved
/// price/tax snapshot then stands even if masters change later.
/// </summary>
public sealed record AddSaleLineCommand(Guid SaleId, AddSaleLineRequest Request,
    PosActor? Actor = null, PosActor? Approver = null)
    : ICommand<SaleLineResponse>;

public sealed class AddSaleLineCommandValidator : AbstractValidator<AddSaleLineCommand>
{
    public AddSaleLineCommandValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
        RuleFor(x => x.Request.UnitPrice).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.Discount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.TaxRate).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.BatchId).NotEmpty().When(x => x.Request.BatchId.HasValue);
        RuleFor(x => x.Request.PackMultiplier).GreaterThan(0);
    }
}

public sealed class AddSaleLineCommandHandler
    : IRequestHandler<AddSaleLineCommand, Result<SaleLineResponse>>
{
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IStoreAssortmentRepository? _assortment;
    private readonly IMasterPackRepository? _pack;
    private readonly MoneyAuthorityResolver? _authority;
    private readonly IPosAuditLogRepository? _audit;

    public AddSaleLineCommandHandler(ISaleRepository sales, ISaleLineRepository lines,
        IUnitOfWork uow, IStoreAssortmentRepository? assortment = null,
        IMasterPackRepository? pack = null,
        IStorePriceListAssignmentRepository? assignments = null,
        MoneyAuthorityOptions? options = null,
        IPosAuditLogRepository? audit = null)
    {
        _sales = sales;
        _lines = lines;
        _uow = uow;
        _assortment = assortment;
        _pack = pack;
        _authority = pack is null ? null
            : new MoneyAuthorityResolver(pack, assignments, options);
        _audit = audit;
    }

    public async Task<Result<SaleLineResponse>> Handle(AddSaleLineCommand cmd,
        CancellationToken ct)
    {
        var sale = await _sales.GetByIdAsync(cmd.SaleId, ct);
        if (sale is null)
        {
            return Result<SaleLineResponse>.Failure(Errors.NotFound("Sale"));
        }

        if (sale.Status != Domain.Sale.Draft)
        {
            return Result<SaleLineResponse>.Failure(Errors.Validation(
                $"Lines can only be added to a DRAFT sale (current status: {sale.Status})."));
        }

        var request = cmd.Request;
        var sellable = await SellabilityChecker.CheckAsync(
            _assortment, _pack, sale.StoreId, request.SkuId, ct);
        if (sellable.IsFailure)
        {
            return Result<SaleLineResponse>.Failure(sellable.Error!);
        }

        // S-E2.14: expired goods cannot sell; serial captured when given.
        if (request.ExpiryDate is { } expiry
            && expiry < DateOnly.FromDateTime(DateTime.UtcNow))
        {
            return Result<SaleLineResponse>.Failure(Errors.Validation(
                $"Batch expired on {expiry} — expired stock cannot be sold."));
        }

        Domain.SaleLine line;
        if (_authority is null)
        {
            // Pre-Slice-6 unit construction only; production DI always
            // supplies the pack, so authority is unconditional there.
            var legacy = Domain.SaleLine.Create(cmd.SaleId, request.SkuId,
                request.Qty, request.UnitPrice, request.Discount,
                request.TaxRate, request.BatchId);
            if (legacy.IsFailure)
                return Result<SaleLineResponse>.Failure(legacy.Error!);
            line = legacy.Value!;
        }
        else
        {
            var actorResult = PosActor.Require(cmd.Actor);
            if (actorResult.IsFailure)
                return Result<SaleLineResponse>.Failure(actorResult.Error!);
            var actor = actorResult.Value!;
            var scope = actor.RequireStore(sale.StoreId);
            if (scope.IsFailure)
                return Result<SaleLineResponse>.Failure(scope.Error!);

            var resolved = await _authority.ResolveAsync(sale.StoreId,
                request.SkuId, request.CustomerStateCode, ct);
            var price = resolved.IsSuccess ? resolved.Value!.UnitPrice : 0m;
            var taxRate = resolved.IsSuccess ? resolved.Value!.TaxRate : 0m;
            var cessRate = resolved.IsSuccess ? resolved.Value!.CessRate : 0m;
            var hsn = resolved.IsSuccess ? resolved.Value!.HsnCode : null;
            var inclusive = resolved.IsSuccess
                ? resolved.Value!.TaxInclusive
                : _authority.Options.PriceIncludesTax;
            var interState = _authority.IsInterState(request.CustomerStateCode);
            var source = "SERVER_PACK";
            Guid? priceListId = resolved.IsSuccess
                ? resolved.Value!.PriceListId : null;
            long? packVersion = resolved.IsSuccess
                ? resolved.Value!.PackVersion : null;

            // Manager override is the only way past a failed resolution
            // or to a non-master price/rate (S-E2.3/S-E2.4 exit checks).
            var wantsOverride = request.OverridePrice.HasValue
                || request.OverrideTaxRate.HasValue;
            if (resolved.IsFailure && !wantsOverride)
            {
                return Result<SaleLineResponse>.Failure(resolved.Error!);
            }
            if (wantsOverride)
            {
                if (string.IsNullOrWhiteSpace(request.OverrideReason))
                    return Result<SaleLineResponse>.Failure(Errors.Validation(
                        "A price/tax override needs a reason."));
                var permission = request.OverridePrice.HasValue
                    ? "pos.price.override" : "pos.tax.override";
                var approver = PosActor.RequireApprover(actor, cmd.Approver,
                    permission, sale.StoreId);
                if (approver.IsFailure)
                    return Result<SaleLineResponse>.Failure(approver.Error!);
                if (request.OverridePrice is { } op) price = op;
                if (request.OverrideTaxRate is { } ot) taxRate = ot;
                if (resolved.IsFailure && (!request.OverridePrice.HasValue
                        || !request.OverrideTaxRate.HasValue))
                {
                    return Result<SaleLineResponse>.Failure(Errors.Validation(
                        "Master price/tax could not be resolved (" +
                        resolved.Error!.Message + ") — an override must " +
                        "supply both OverridePrice and OverrideTaxRate."));
                }
                source = "MANAGER_OVERRIDE";
                _audit?.Add(Domain.PosAuditLog.Create(sale.StoreId, sale.TillId,
                    actor.UserId, approver.Value!.UserId,
                    request.OverridePrice.HasValue
                        ? Domain.PosAuditLog.PriceOverride
                        : Domain.PosAuditLog.TaxOverride,
                    "Sale", sale.Id, request.OverrideReason,
                    $"sku={request.SkuId} price={price} taxRate={taxRate} " +
                    $"clientPrice={request.UnitPrice}").Value!);
            }

            // Discount authority (S-E2.5): reason code + cashier cap.
            if (request.Discount > 0)
            {
                if (string.IsNullOrWhiteSpace(request.DiscountReasonCode))
                    return Result<SaleLineResponse>.Failure(Errors.Validation(
                        "A discount needs a reason code."));
                var gross = request.Qty * price;
                var cap = gross * _authority.Options.CashierDiscountCapPercent / 100m;
                if (request.Discount > cap && !actor.Has("pos.discount.override"))
                {
                    var approver = PosActor.RequireApprover(actor, cmd.Approver,
                        "pos.discount.override", sale.StoreId);
                    if (approver.IsFailure)
                        return Result<SaleLineResponse>.Failure(Errors.Forbidden(
                            $"Discount {request.Discount} exceeds the cashier " +
                            $"cap of {_authority.Options.CashierDiscountCapPercent}% " +
                            $"({cap:0.00} on this line). A manager must approve " +
                            "it with their own sign-in."));
                    _audit?.Add(Domain.PosAuditLog.Create(sale.StoreId, sale.TillId,
                        actor.UserId, approver.Value!.UserId,
                        Domain.PosAuditLog.DiscountOverride, "Sale", sale.Id,
                        request.DiscountReasonCode,
                        $"sku={request.SkuId} discount={request.Discount} gross={gross}").Value!);
                }
            }

            var created = Domain.SaleLine.CreateAuthoritative(cmd.SaleId,
                request.SkuId, request.Qty, price, request.Discount, taxRate,
                request.BatchId, hsn, inclusive, interState, cessRate, source,
                priceListId, packVersion, request.UnitPrice,
                request.DiscountReasonCode, request.SellUomId,
                request.PackMultiplier, request.SerialNumber,
                request.ExpiryDate);
            if (created.IsFailure)
                return Result<SaleLineResponse>.Failure(created.Error!);
            line = created.Value!;
        }

        _lines.Add(line);
        var allLines = await ListLinesAsync(cmd.SaleId, ct);
        allLines.Add(line);
        var recalculated = sale.Recalculate(allLines);
        if (recalculated.IsFailure)
        {
            return Result<SaleLineResponse>.Failure(recalculated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SaleLineResponse>.Success(SaleLineResponse.From(line));
    }

    private async Task<List<Domain.SaleLine>> ListLinesAsync(Guid saleId,
        CancellationToken ct)
    {
        var lines = new List<Domain.SaleLine>();
        var page = 1;
        while (true)
        {
            var batch = await _lines.ListAsync(l => l.SaleId == saleId,
                new PaginationParams(page, 100), ct);
            lines.AddRange(batch.Items);
            if (batch.Items.Count < 100)
            {
                break;
            }

            page++;
        }

        return lines;
    }
}
