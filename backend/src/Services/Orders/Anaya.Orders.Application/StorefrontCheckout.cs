using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Orders.Application;

/// <summary>
/// Storefront COD checkout (C7, Babi approved 2026-12-21). Additive to the
/// C6/G5 own-orders reads; no staff endpoint changes. Every route is gated
/// by the customer JWT in the Api layer and pinned to that customer +
/// tenant — body tenantId must equal the token tenant or the request is
/// rejected, never trusted.
///
/// Server authority: the client sends only skuId + quantity. Unit price
/// comes from Pricing's effective-price read, GST rate/HSN/listed from
/// Catalog's tax-rates read, ATP from Inventory's availability read (the
/// three C6 public storefront reads + the C7 Catalog tax-rates read),
/// resolved synchronously through <see cref="IStorefrontCheckoutAuthority"/>.
/// Client totals/prices are not in the contract at all. Selling prices are
/// tax-inclusive (adopted Slice 6 rule): subtotal is the tax-inclusive
/// goods total, taxTotal is the GST portion inside it, and
/// grandTotal = subtotal + deliveryCharge (deliveryCharge includes the
/// COD fee, which is also reported separately as codFee).
///
/// Placement creates the order DRAFT -> CONFIRMED in one transaction with
/// the delivery slot booked (Version concurrency token on the slot) and
/// the existing OrderConfirmed outbox event, so Inventory reserves stock
/// through the existing L3 leg. ATP is checked synchronously before
/// placement; the reservation itself remains the existing async leg, so
/// two simultaneous checkouts for the last unit can both pass the ATP
/// check and the second reservation then fails in Inventory — that
/// oversell window is inherited from the event architecture and is
/// documented in STOREFRONT_EXIT_CHECK.md, not hidden.
///
/// Slice A: loyalty redeem is live — quote is read-only, placement
/// redeems in Customer (idempotent, balance-checked) after the
/// synchronous Inventory reserve, and compensates (reverse points +
/// release stock) if order placement then fails. Points are capped so
/// the COD total never goes negative; insufficient balance is a 422,
/// never a silent partial redeem.
/// </summary>

// ------------------------------------------------------------------ DTOs

public sealed record StorefrontCheckoutLineRequest(Guid SkuId, decimal Quantity);

public sealed record StorefrontCheckoutAddressRequest(
    string? FullName, string? Phone, string? Line1, string? Line2,
    string? City, string? State, string? Pincode);

public sealed record StorefrontCheckoutRequest(
    Guid TenantId, Guid StoreId, string? IdempotencyKey,
    IReadOnlyList<StorefrontCheckoutLineRequest>? Lines,
    Guid? AddressId, StorefrontCheckoutAddressRequest? Address,
    Guid? DeliverySlotId, DateTimeOffset? SlotStart,
    string? Pincode, string? PaymentMethod, int? LoyaltyPointsToRedeem);

public sealed record StorefrontLineError(
    Guid? SkuId, string Code, string Message, decimal? AvailableQty);

public sealed record StorefrontCheckoutError(
    int Status, string Code, string Message,
    IReadOnlyList<StorefrontLineError> LineErrors);

/// <summary>Structured outcome so checkout can answer the contracted
/// {code, message, lineErrors} shape with honest 409/422/503 statuses
/// instead of the staff Result -> ProblemDetails mapping.</summary>
public sealed record StorefrontOutcome<T>(T? Value, StorefrontCheckoutError? Error)
{
    public bool IsSuccess => Error is null;
    public static StorefrontOutcome<T> Ok(T value) => new(value, null);
    public static StorefrontOutcome<T> Fail(int status, string code, string message,
        IReadOnlyList<StorefrontLineError>? lineErrors = null) =>
        new(default, new StorefrontCheckoutError(
            status, code, message, lineErrors ?? []));
}

public sealed record StorefrontCheckoutLineResponse(
    Guid SkuId, decimal Quantity, decimal UnitPrice, decimal TaxPercent,
    decimal LineTotal, decimal TaxAmount);

public sealed record StorefrontDeliverySlotResponse(
    Guid Id, DateOnly Date, TimeOnly StartTime, TimeOnly EndTime,
    int Capacity, int BookedCount, int Remaining, bool Available, string Label)
{
    public static StorefrontDeliverySlotResponse From(Domain.DeliverySlot slot) => new(
        slot.Id, slot.SlotDate, slot.StartTime, slot.EndTime,
        slot.Capacity, slot.BookedCount,
        Math.Max(0, slot.Capacity - slot.BookedCount),
        slot.IsActive && slot.BookedCount < slot.Capacity,
        $"{slot.SlotDate:yyyy-MM-dd} {slot.StartTime:HH:mm}–{slot.EndTime:HH:mm}");
}

public sealed record StorefrontCheckoutResponse(
    Guid OrderId, string OrderNumber, string Status,
    IReadOnlyList<StorefrontCheckoutLineResponse> Lines,
    decimal Subtotal, decimal TaxTotal, decimal DeliveryCharge, decimal CodFee,
    decimal LoyaltyDiscount, decimal GrandTotal, string Currency,
    StorefrontDeliverySlotResponse? DeliverySlot, string PaymentMethod,
    DateTimeOffset PlacedAt, bool IdempotentReplay);

public sealed record StorefrontQuoteResponse(
    IReadOnlyList<StorefrontCheckoutLineResponse> Lines,
    decimal Subtotal, decimal TaxTotal, decimal DeliveryCharge, decimal CodFee,
    decimal LoyaltyDiscount, decimal GrandTotal, string Currency,
    StorefrontDeliverySlotResponse? DeliverySlot, string PaymentMethod,
    bool Available, bool Serviceable, bool SlotAvailable,
    IReadOnlyList<StorefrontLineError> LineErrors);

public sealed record StorefrontDeliverySlotsResponse(
    bool Serviceable, decimal? DeliveryCharge, decimal? CodFee,
    decimal? FreeAboveAmount, string Currency,
    IReadOnlyList<StorefrontDeliverySlotResponse> Slots);

public sealed record StorefrontCancelResponse(
    Guid OrderId, string OrderNumber, string Status);

public sealed record StorefrontReorderLine(
    Guid SkuId, decimal Quantity, decimal? UnitPrice, decimal? TaxPercent,
    decimal? LineTotal, decimal AvailableQty, bool Available);

public sealed record StorefrontReorderResponse(
    Guid SourceOrderId, Guid? StoreId,
    IReadOnlyList<StorefrontReorderLine> Lines,
    decimal Subtotal, decimal TaxTotal, string Currency, bool AllAvailable,
    IReadOnlyList<StorefrontLineError> LineErrors);

// ------------------------------------------------------- authority seam

/// <summary>What the server resolved for one SKU (price/tax/ATP authority).</summary>
public sealed record StorefrontAuthorityLine(
    Guid SkuId, bool Listed, decimal? UnitPrice, decimal? TaxPercent,
    decimal CessPercent, string? HsnCode, decimal Atp);

public sealed record StorefrontAddressSnapshot(
    string FullName, string Phone, string Line1, string? Line2,
    string City, string? State, string Pincode);

/// <summary>
/// Synchronous read authority for checkout. Infrastructure implements this
/// over the Catalog/Pricing/Inventory/Customer storefront HTTP reads;
/// a failure Result means the authority could not be reached (checkout
/// answers 503, never guesses a price/tax/ATP).
/// </summary>
public interface IStorefrontCheckoutAuthority
{
    Task<Result<IReadOnlyList<StorefrontAuthorityLine>>> ResolveLinesAsync(
        Guid tenantId, Guid storeId, IReadOnlyList<Guid> skuIds,
        CancellationToken ct = default);

    /// <summary>Own address by id, resolved by forwarding the customer's
    /// own bearer token to Customer's /me/addresses. Success(null) = no
    /// such own address; failure = Customer unreachable.</summary>
    Task<Result<StorefrontAddressSnapshot?>> ResolveAddressAsync(
        Guid addressId, string? bearerToken, CancellationToken ct = default);

    /// <summary>Slice A synchronous reserve (Inventory): atomic
    /// check-and-hold keyed by the pre-generated order id. Conflict =
    /// last unit gone (409); failure = authority unavailable (503).</summary>
    Task<Result<bool>> ReserveStockAsync(Guid tenantId, Guid storeId,
        Guid orderId, IReadOnlyList<StorefrontCheckoutLineResponse> lines,
        CancellationToken ct = default);

    Task ReleaseStockAsync(Guid tenantId, Guid orderId,
        CancellationToken ct = default);

    /// <summary>Slice A loyalty quote/redeem/reverse in Customer, pinned
    /// to the customer's own bearer token.</summary>
    Task<Result<StorefrontLoyaltyQuote>> QuoteLoyaltyAsync(
        string? bearerToken, int points, CancellationToken ct = default);
    Task<Result<StorefrontLoyaltyRedeem>> RedeemLoyaltyAsync(
        string? bearerToken, int points, Guid orderId, string idempotencyKey,
        CancellationToken ct = default);
    Task ReverseLoyaltyAsync(string? bearerToken, int points, Guid orderId,
        string idempotencyKey, CancellationToken ct = default);
}

public sealed record StorefrontLoyaltyQuote(int Points,
    decimal PointValueRupees, decimal Discount, int PointsBalance,
    bool Valid, string? Reason);
public sealed record StorefrontLoyaltyRedeem(int PointsRedeemed,
    decimal Discount, int PointsBalance, bool IdempotentReplay);

/// <summary>Config (StorefrontCheckout:*). Base URLs default to the
/// localhost service ports; docker/compose overrides with DNS names.</summary>
public sealed class StorefrontCheckoutOptions
{
    public string CatalogBaseUrl { get; set; } = "http://localhost:5002";
    public string PricingBaseUrl { get; set; } = "http://localhost:5003";
    public string InventoryBaseUrl { get; set; } = "http://localhost:5006";
    public string CustomerBaseUrl { get; set; } = "http://localhost:5011";
    /// <summary>Channel code storefront orders are placed on; created on
    /// first checkout for the tenant when absent.</summary>
    public string ChannelCode { get; set; } = "STOREFRONT";
    public string ChannelName { get; set; } = "Storefront";
}

// ----------------------------------------------------------------- math

public static class StorefrontCheckoutMath
{
    public static decimal Round(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>GST portion inside a tax-inclusive line total (shared
    /// TaxEngine, same computation as POS/Orders invoicing).</summary>
    public static decimal LineTax(decimal lineTotal, decimal taxPercent)
    {
        var tax = TaxEngine.Compute(new TaxInput(lineTotal, taxPercent));
        return tax.IsSuccess ? tax.Value!.TaxAmount : 0m;
    }

    public static (decimal Subtotal, decimal TaxTotal) Totals(
        IEnumerable<StorefrontCheckoutLineResponse> lines)
    {
        var list = lines.ToList();
        return (Round(list.Sum(l => l.LineTotal)),
            Round(list.Sum(l => l.TaxAmount)));
    }
}

// -------------------------------------------------------------- commands

public sealed record PlaceStorefrontCheckoutCommand(
    Guid CustomerId, Guid TenantId, string? BearerToken,
    StorefrontCheckoutRequest Request)
    : IRequest<StorefrontOutcome<StorefrontCheckoutResponse>>;

public sealed record QuoteStorefrontCheckoutCommand(
    Guid CustomerId, Guid TenantId, string? BearerToken,
    StorefrontCheckoutRequest Request)
    : IRequest<StorefrontOutcome<StorefrontQuoteResponse>>;

public sealed record GetStorefrontDeliverySlotsQuery(
    Guid TenantId, Guid? QueryTenantId, Guid StoreId, string? Pincode,
    DateOnly? Date)
    : IRequest<StorefrontOutcome<StorefrontDeliverySlotsResponse>>;

public sealed record CancelStorefrontOrderCommand(
    Guid CustomerId, Guid TenantId, Guid OrderId)
    : IRequest<StorefrontOutcome<StorefrontCancelResponse>>;

public sealed record ReorderStorefrontOrderCommand(
    Guid CustomerId, Guid TenantId, Guid OrderId)
    : IRequest<StorefrontOutcome<StorefrontReorderResponse>>;

// --------------------------------------------------------------- engine

internal sealed record PreparedCheckout(
    IReadOnlyList<StorefrontCheckoutLineResponse> Lines,
    IReadOnlyList<StorefrontAuthorityLine> Authority,
    decimal Subtotal, decimal TaxTotal,
    decimal DeliveryCharge, decimal CodFee,
    Domain.DeliverySlot Slot, bool Serviceable, bool SlotAvailable,
    StorefrontAddressSnapshot Address, string Pincode,
    IReadOnlyList<StorefrontLineError> StockErrors);

internal sealed class StorefrontCheckoutEngine(
    IOrdersDbContext db, IStorefrontCheckoutAuthority authority)
{
    public const int MaxLines = 50;
    public const decimal MaxQuantityPerLine = 1000m;

    /// <summary>Validates + prices a checkout/quote request. Fatal
    /// problems return an outcome error; ATP/serviceability/slot-full are
    /// reported in the prepared result so quote can answer 200 with
    /// available=false while checkout maps them to 409/422.</summary>
    public async Task<StorefrontOutcome<PreparedCheckout>> PrepareAsync(
        Guid tenantId, string? bearerToken, StorefrontCheckoutRequest request,
        CancellationToken ct)
    {
        StorefrontOutcome<PreparedCheckout> Fail(int status, string code,
            string message, IReadOnlyList<StorefrontLineError>? errors = null) =>
            StorefrontOutcome<PreparedCheckout>.Fail(status, code, message, errors);

        if (request.TenantId != tenantId)
        {
            return Fail(422, "TENANT_MISMATCH",
                "tenantId does not match the customer token tenant.");
        }

        if (request.StoreId == Guid.Empty)
        {
            return Fail(422, "VALIDATION", "storeId is required.");
        }

        var payment = string.IsNullOrWhiteSpace(request.PaymentMethod)
            ? Domain.Order.Cod
            : request.PaymentMethod.Trim().ToUpperInvariant();
        if (payment != Domain.Order.Cod)
        {
            return Fail(422, "PAYMENT_METHOD_UNSUPPORTED",
                "Only COD is supported at storefront checkout; online " +
                "payment is not configured.");
        }

        if (request.LoyaltyPointsToRedeem is < 0)
        {
            return Fail(422, "VALIDATION",
                "loyaltyPointsToRedeem cannot be negative.");
        }

        if (request.Lines is null || request.Lines.Count == 0)
        {
            return Fail(422, "VALIDATION", "At least one line is required.");
        }

        if (request.Lines.Count > MaxLines)
        {
            return Fail(422, "VALIDATION",
                $"At most {MaxLines} lines per checkout.");
        }

        // Merge duplicate SKUs so ATP is checked against the true total.
        var merged = new List<StorefrontCheckoutLineRequest>();
        foreach (var line in request.Lines)
        {
            if (line.SkuId == Guid.Empty || line.Quantity <= 0
                || line.Quantity > MaxQuantityPerLine)
            {
                return Fail(422, "VALIDATION",
                    "Each line needs a skuId and a quantity between 0 and " +
                    $"{MaxQuantityPerLine}.",
                    [new StorefrontLineError(
                        line.SkuId == Guid.Empty ? null : line.SkuId,
                        "VALIDATION", "Invalid skuId or quantity.", null)]);
            }

            var existing = merged.FindIndex(l => l.SkuId == line.SkuId);
            if (existing >= 0)
            {
                merged[existing] = merged[existing] with
                {
                    Quantity = merged[existing].Quantity + line.Quantity,
                };
            }
            else
            {
                merged.Add(line);
            }
        }

        // Address: own saved address (forwarded customer token) or inline.
        StorefrontAddressSnapshot address;
        if (request.AddressId is { } addressId && addressId != Guid.Empty)
        {
            var resolved = await authority.ResolveAddressAsync(
                addressId, bearerToken, ct);
            if (resolved.IsFailure)
            {
                return Fail(503, "AUTHORITY_UNAVAILABLE",
                    "Saved addresses could not be loaded; try again.");
            }

            if (resolved.Value is null)
            {
                return Fail(422, "ADDRESS_NOT_FOUND",
                    "That saved address does not exist for this customer.");
            }

            address = resolved.Value;
        }
        else if (request.Address is { } inline)
        {
            if (string.IsNullOrWhiteSpace(inline.FullName)
                || string.IsNullOrWhiteSpace(inline.Phone)
                || string.IsNullOrWhiteSpace(inline.Line1)
                || string.IsNullOrWhiteSpace(inline.City)
                || string.IsNullOrWhiteSpace(inline.Pincode))
            {
                return Fail(422, "ADDRESS_INCOMPLETE",
                    "Address needs fullName, phone, line1, city and pincode.");
            }

            address = new StorefrontAddressSnapshot(
                inline.FullName.Trim(), inline.Phone.Trim(),
                inline.Line1.Trim(), inline.Line2?.Trim(),
                inline.City.Trim(), inline.State?.Trim(),
                inline.Pincode.Trim());
        }
        else
        {
            return Fail(422, "ADDRESS_REQUIRED",
                "Provide addressId (saved address) or an inline address.");
        }

        var pincode = string.IsNullOrWhiteSpace(request.Pincode)
            ? address.Pincode
            : request.Pincode.Trim();
        if (!string.Equals(pincode, address.Pincode,
                StringComparison.OrdinalIgnoreCase))
        {
            return Fail(422, "PINCODE_MISMATCH",
                "pincode does not match the delivery address pincode.");
        }

        // Price / tax / ATP authority — server-side, never client-sent.
        var skuIds = merged.Select(l => l.SkuId).ToList();
        var authorityResult = await authority.ResolveLinesAsync(
            tenantId, request.StoreId, skuIds, ct);
        if (authorityResult.IsFailure)
        {
            return Fail(503, "AUTHORITY_UNAVAILABLE",
                "Price, tax or availability could not be verified; " +
                "no order was placed. Try again.");
        }

        var bySku = authorityResult.Value!.ToDictionary(a => a.SkuId);
        var lineErrors = new List<StorefrontLineError>();
        var stockErrors = new List<StorefrontLineError>();
        var priced = new List<StorefrontCheckoutLineResponse>();
        var authorityLines = new List<StorefrontAuthorityLine>();
        foreach (var line in merged)
        {
            if (!bySku.TryGetValue(line.SkuId, out var resolved) || !resolved.Listed)
            {
                lineErrors.Add(new StorefrontLineError(line.SkuId,
                    "SKU_NOT_AVAILABLE",
                    "This product is not available for ordering.", 0m));
                continue;
            }

            authorityLines.Add(resolved);
            if (resolved.UnitPrice is null or <= 0)
            {
                lineErrors.Add(new StorefrontLineError(line.SkuId,
                    "PRICE_UNAVAILABLE",
                    "No selling price is published for this product at " +
                    "this store.", null));
                continue;
            }

            if (resolved.TaxPercent is null)
            {
                lineErrors.Add(new StorefrontLineError(line.SkuId,
                    "TAX_UNAVAILABLE",
                    "GST rate is not configured for this product; it " +
                    "cannot be billed until the HSN master is fixed.", null));
                continue;
            }

            if (resolved.CessPercent > 0)
            {
                lineErrors.Add(new StorefrontLineError(line.SkuId,
                    "TAX_CESS_UNSUPPORTED",
                    "This product carries GST cess, which storefront " +
                    "checkout cannot bill yet.", null));
                continue;
            }

            var lineTotal = StorefrontCheckoutMath.Round(
                resolved.UnitPrice.Value * line.Quantity);
            priced.Add(new StorefrontCheckoutLineResponse(
                line.SkuId, line.Quantity, resolved.UnitPrice.Value,
                resolved.TaxPercent.Value, lineTotal,
                StorefrontCheckoutMath.LineTax(
                    lineTotal, resolved.TaxPercent.Value)));
            if (line.Quantity > resolved.Atp)
            {
                stockErrors.Add(new StorefrontLineError(line.SkuId,
                    "INSUFFICIENT_STOCK",
                    $"Only {resolved.Atp} available at this store.",
                    resolved.Atp));
            }
        }

        if (lineErrors.Count > 0)
        {
            return Fail(422, "LINE_ERRORS",
                "Some lines cannot be ordered; no order was placed.",
                lineErrors);
        }

        // Serviceability (fail-closed, same rule as staff delivery setup).
        var serviceable = await db.ServiceableAreas.AsNoTracking().AnyAsync(
            a => a.Pincode == pincode && a.IsActive
                && (a.StoreId == null || a.StoreId == request.StoreId), ct);

        // Slot: by id, or by slotStart (date + start time at this store).
        Domain.DeliverySlot? slot = null;
        if (request.DeliverySlotId is { } slotId && slotId != Guid.Empty)
        {
            slot = await db.DeliverySlots.FirstOrDefaultAsync(
                s => s.Id == slotId, ct);
        }
        else if (request.SlotStart is { } slotStart)
        {
            var date = DateOnly.FromDateTime(slotStart.UtcDateTime);
            var time = TimeOnly.FromDateTime(slotStart.UtcDateTime);
            slot = await db.DeliverySlots
                .Where(s => s.SlotDate == date && s.StartTime == time
                    && (s.StoreId == null || s.StoreId == request.StoreId))
                .OrderBy(s => s.Id)
                .FirstOrDefaultAsync(ct);
        }
        else
        {
            return Fail(422, "SLOT_REQUIRED",
                "Provide deliverySlotId or slotStart.");
        }

        if (slot is null || (slot.StoreId.HasValue
                && slot.StoreId.Value != request.StoreId))
        {
            return Fail(422, "SLOT_NOT_FOUND",
                "That delivery slot does not exist for this store.");
        }

        if (slot.SlotDate < DateOnly.FromDateTime(DateTime.UtcNow))
        {
            return Fail(422, "SLOT_IN_PAST",
                "That delivery slot is in the past.");
        }

        var (subtotal, taxTotal) = StorefrontCheckoutMath.Totals(priced);

        // Delivery charge from the active charge rule (Slice 9 S-E7.10),
        // derived server-side; no rule = fail closed, never silent ₹0.
        var rule = await db.DeliveryChargeRules.AsNoTracking()
            .Where(r => r.IsActive)
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            .FirstOrDefaultAsync(ct);
        if (rule is null)
        {
            return Fail(422, "DELIVERY_CHARGE_NOT_CONFIGURED",
                "Delivery charges are not configured for this store yet.");
        }

        var (deliveryCharge, codFee) = rule.Quote(
            subtotal, null, isCod: true, slotSurchargeApplies: false);
        var slotAvailable = slot.IsActive && slot.BookedCount < slot.Capacity;

        return StorefrontOutcome<PreparedCheckout>.Ok(new PreparedCheckout(
            priced, authorityLines, subtotal, taxTotal,
            deliveryCharge, codFee, slot, serviceable, slotAvailable,
            address, pincode, stockErrors));
    }
}

/// <summary>Slice A loyalty cap: redeem at most the requested points,
/// never more than the balance (insufficient = explicit error, no silent
/// partial), and never more than the order total is worth.</summary>
internal static class StorefrontLoyaltyPlan
{
    public static (int Points, decimal Discount, string? Error) Resolve(
        StorefrontLoyaltyQuote? quote, int requested, decimal grandBefore)
    {
        if (requested <= 0) return (0, 0m, null);
        if (quote is null || quote.PointValueRupees <= 0)
            return (0, 0m, "Loyalty point value is not configured.");
        if (requested > quote.PointsBalance)
            return (0, 0m,
                $"Only {quote.PointsBalance} loyalty points available; " +
                $"{requested} requested.");
        var maxByTotal = (int)Math.Floor(grandBefore / quote.PointValueRupees);
        var points = Math.Min(requested, maxByTotal);
        if (points <= 0)
            return (0, 0m, "Order total is below one loyalty point's value.");
        return (points,
            StorefrontCheckoutMath.Round(points * quote.PointValueRupees), null);
    }
}

// -------------------------------------------------------------- handlers

public sealed class QuoteStorefrontCheckoutCommandHandler(
    IOrdersDbContext db, IStorefrontCheckoutAuthority authority)
    : IRequestHandler<QuoteStorefrontCheckoutCommand,
        StorefrontOutcome<StorefrontQuoteResponse>>
{
    public async Task<StorefrontOutcome<StorefrontQuoteResponse>> Handle(
        QuoteStorefrontCheckoutCommand cmd, CancellationToken ct)
    {
        var prepared = await new StorefrontCheckoutEngine(db, authority)
            .PrepareAsync(cmd.TenantId, cmd.BearerToken, cmd.Request, ct);
        if (!prepared.IsSuccess)
        {
            return new StorefrontOutcome<StorefrontQuoteResponse>(
                null, prepared.Error);
        }

        var p = prepared.Value!;
        var errors = new List<StorefrontLineError>(p.StockErrors);
        if (!p.Serviceable)
        {
            errors.Add(new StorefrontLineError(null, "UNSERVICEABLE_PINCODE",
                $"Pincode {p.Pincode} is not serviceable for home " +
                "delivery from this store.", null));
        }

        if (!p.SlotAvailable)
        {
            errors.Add(new StorefrontLineError(null, "SLOT_FULL",
                "That delivery slot is full.", null));
        }

        var deliveryTotal = StorefrontCheckoutMath.Round(
            p.DeliveryCharge + p.CodFee);
        var loyaltyDiscount = 0m;
        var requestedPoints = cmd.Request.LoyaltyPointsToRedeem ?? 0;
        if (requestedPoints > 0)
        {
            var quote = await authority.QuoteLoyaltyAsync(
                cmd.BearerToken, requestedPoints, ct);
            if (quote.IsFailure)
                return StorefrontOutcome<StorefrontQuoteResponse>.Fail(
                    503, "AUTHORITY_UNAVAILABLE",
                    "Loyalty balance could not be verified; try again.");
            var plan = StorefrontLoyaltyPlan.Resolve(quote.Value,
                requestedPoints, p.Subtotal + deliveryTotal);
            if (plan.Error is not null)
                errors.Add(new StorefrontLineError(null,
                    "LOYALTY_INSUFFICIENT", plan.Error, null));
            else
                loyaltyDiscount = plan.Discount;
        }
        return StorefrontOutcome<StorefrontQuoteResponse>.Ok(
            new StorefrontQuoteResponse(
                p.Lines, p.Subtotal, p.TaxTotal, deliveryTotal, p.CodFee,
                loyaltyDiscount,
                StorefrontCheckoutMath.Round(
                    p.Subtotal + deliveryTotal - loyaltyDiscount),
                "INR", StorefrontDeliverySlotResponse.From(p.Slot),
                Domain.Order.Cod,
                p.Serviceable && p.SlotAvailable && p.StockErrors.Count == 0,
                p.Serviceable, p.SlotAvailable, errors));
    }
}

public sealed class PlaceStorefrontCheckoutCommandHandler(
    IOrdersDbContext db, IStorefrontCheckoutAuthority authority,
    IOutboxWriter outbox, StorefrontCheckoutOptions options)
    : IRequestHandler<PlaceStorefrontCheckoutCommand,
        StorefrontOutcome<StorefrontCheckoutResponse>>
{
    public async Task<StorefrontOutcome<StorefrontCheckoutResponse>> Handle(
        PlaceStorefrontCheckoutCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;
        if (request.TenantId != cmd.TenantId)
        {
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                422, "TENANT_MISMATCH",
                "tenantId does not match the customer token tenant.");
        }

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey)
            || request.IdempotencyKey.Trim().Length > 100)
        {
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                422, "IDEMPOTENCY_KEY_REQUIRED",
                "idempotencyKey is required (max 100 characters) so a " +
                "retry never places a second order.");
        }

        // Scoped to the customer: same key + same customer replays the
        // original order; the same key from another customer is distinct.
        var scopedKey = $"sf:{cmd.CustomerId:N}:{request.IdempotencyKey.Trim()}";
        var replay = await FindReplayAsync(cmd.CustomerId, scopedKey, ct);
        if (replay is not null)
        {
            return StorefrontOutcome<StorefrontCheckoutResponse>.Ok(replay);
        }

        var prepared = await new StorefrontCheckoutEngine(db, authority)
            .PrepareAsync(cmd.TenantId, cmd.BearerToken, request, ct);
        if (!prepared.IsSuccess)
        {
            return new StorefrontOutcome<StorefrontCheckoutResponse>(
                null, prepared.Error);
        }

        var p = prepared.Value!;
        if (!p.Serviceable)
        {
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                422, "UNSERVICEABLE_PINCODE",
                $"Pincode {p.Pincode} is not serviceable for home " +
                "delivery from this store; no order was placed.");
        }

        if (!p.SlotAvailable)
        {
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                409, "SLOT_FULL",
                "That delivery slot is full; no order was placed. " +
                "Pick another slot.");
        }

        if (p.StockErrors.Count > 0)
        {
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                409, "INSUFFICIENT_STOCK",
                "Some lines exceed available stock; no order was placed.",
                p.StockErrors);
        }

        var now = DateTimeOffset.UtcNow;
        var channel = await db.Channels.FirstOrDefaultAsync(
            c => c.Code == options.ChannelCode, ct);
        if (channel is null)
        {
            var createdChannel = Domain.Channel.Create(
                options.ChannelCode, options.ChannelName);
            if (createdChannel.IsFailure)
            {
                return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                    503, "CHANNEL_NOT_CONFIGURED",
                    "Storefront channel is not configured.");
            }

            channel = createdChannel.Value!;
            channel.TenantId = cmd.TenantId;
            channel.CreatedAt = now;
            channel.UpdatedAt = now;
            db.Channels.Add(channel);
        }

        var orderNumber =
            $"SF-{now:yyyyMMdd}-{Guid.NewGuid():N}"[..24].ToUpperInvariant();
        var orderId = Guid.NewGuid();
        var created = Domain.Order.Create(orderNumber, channel.Id, null,
            cmd.CustomerId, request.StoreId,
            DateOnly.FromDateTime(now.UtcDateTime), scopedKey, orderId);
        if (created.IsFailure)
        {
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                422, "VALIDATION", created.Error!.Message);
        }

        var order = created.Value!;
        order.TenantId = cmd.TenantId;
        order.CreatedAt = now;
        order.UpdatedAt = now;

        var addressLine = string.IsNullOrWhiteSpace(p.Address.Line2)
            ? p.Address.Line1
            : $"{p.Address.Line1}, {p.Address.Line2}";
        var setDelivery = order.SetDeliveryDetails(
            Domain.Order.HomeDelivery, Domain.Order.Cod,
            Domain.Order.SourceStore, p.Address.FullName, p.Address.Phone,
            addressLine, p.Address.City, p.Pincode, null, null,
            p.Slot.Id, p.DeliveryCharge, p.CodFee, p.Slot.SlotDate);
        if (setDelivery.IsFailure)
        {
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                422, "VALIDATION", setDelivery.Error!.Message);
        }

        var authorityBySku = p.Authority.ToDictionary(a => a.SkuId);
        var lines = new List<Domain.OrderLine>();
        foreach (var line in p.Lines)
        {
            var createdLine = Domain.OrderLine.Create(order.Id, line.SkuId,
                line.Quantity, line.UnitPrice, line.TaxPercent,
                authorityBySku[line.SkuId].HsnCode);
            if (createdLine.IsFailure)
            {
                return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                    422, "VALIDATION", createdLine.Error!.Message);
            }

            var orderLine = createdLine.Value!;
            orderLine.TenantId = cmd.TenantId;
            orderLine.CreatedAt = now;
            orderLine.UpdatedAt = now;
            lines.Add(orderLine);
        }

        var recalculated = order.Recalculate(lines);
        if (recalculated.IsFailure)
        {
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                422, "VALIDATION", recalculated.Error!.Message);
        }

        // Slice A: synchronous reserve closes the last-unit race (the
        // OrderConfirmed leg then no-ops in Inventory), then loyalty
        // redeem. Any failure compensates what already succeeded.
        var reserved = await authority.ReserveStockAsync(cmd.TenantId,
            request.StoreId, order.Id, p.Lines, ct);
        if (reserved.IsFailure)
        {
            return reserved.Error!.Code == "conflict"
                ? StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                    409, "INSUFFICIENT_STOCK",
                    "Some lines just sold out; no order was placed.")
                : StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                    503, "AUTHORITY_UNAVAILABLE",
                    "Stock could not be reserved; no order was placed. Try again.");
        }

        var loyaltyPoints = 0;
        var loyaltyDiscount = 0m;
        var requestedPoints = request.LoyaltyPointsToRedeem ?? 0;
        if (requestedPoints > 0)
        {
            var quote = await authority.QuoteLoyaltyAsync(
                cmd.BearerToken, requestedPoints, ct);
            var plan = quote.IsSuccess
                ? StorefrontLoyaltyPlan.Resolve(quote.Value, requestedPoints,
                    p.Subtotal + p.DeliveryCharge + p.CodFee)
                : (Points: 0, Discount: 0m, Error: (string?)"Loyalty balance could not be verified.");
            if (plan.Error is not null)
            {
                await authority.ReleaseStockAsync(cmd.TenantId, order.Id, ct);
                return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                    quote.IsFailure ? 503 : 422,
                    quote.IsFailure ? "AUTHORITY_UNAVAILABLE" : "LOYALTY_INSUFFICIENT",
                    plan.Error + " No order was placed and no points were redeemed.");
            }
            var redeemed = await authority.RedeemLoyaltyAsync(
                cmd.BearerToken, plan.Points, order.Id,
                request.IdempotencyKey!.Trim(), ct);
            if (redeemed.IsFailure)
            {
                await authority.ReleaseStockAsync(cmd.TenantId, order.Id, ct);
                return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                    redeemed.Error!.Code == "conflict" ? 409 : 503,
                    redeemed.Error.Code == "conflict"
                        ? "LOYALTY_CONFLICT" : "AUTHORITY_UNAVAILABLE",
                    "Loyalty points could not be redeemed; no order was placed.");
            }
            loyaltyPoints = redeemed.Value!.PointsRedeemed;
            loyaltyDiscount = redeemed.Value.Discount;
            var applied = order.ApplyLoyaltyDiscount(
                loyaltyPoints, loyaltyDiscount);
            if (applied.IsFailure)
            {
                await authority.ReverseLoyaltyAsync(cmd.BearerToken,
                    loyaltyPoints, order.Id, request.IdempotencyKey!.Trim(), ct);
                await authority.ReleaseStockAsync(cmd.TenantId, order.Id, ct);
                return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                    422, "VALIDATION", applied.Error!.Message);
            }
            order.Recalculate(lines);
        }


        var booked = p.Slot.Book();
        if (booked.IsFailure)
        {
            await CompensateAsync();
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                409, "SLOT_FULL",
                "That delivery slot is full; no order was placed.");
        }

        var confirmed = order.Confirm();
        if (confirmed.IsFailure)
        {
            await CompensateAsync();
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                422, "VALIDATION", confirmed.Error!.Message);
        }

        async Task CompensateAsync()
        {
            if (loyaltyPoints > 0)
                await authority.ReverseLoyaltyAsync(cmd.BearerToken,
                    loyaltyPoints, order.Id,
                    request.IdempotencyKey!.Trim(), ct);
            await authority.ReleaseStockAsync(cmd.TenantId, order.Id, ct);
        }

        db.Orders.Add(order);
        foreach (var line in lines)
        {
            db.OrderLines.Add(line);
        }

        // Existing reservation leg (L3): Inventory reserves on this event.
        await outbox.AddAsync("Order", order.Id, nameof(OrderConfirmed),
            new OrderConfirmed(cmd.TenantId, order.Id, order.OrderNumber,
                channel.Id, request.StoreId, null, order.TotalAmount,
                lines.Select(l => new OrderLineItem(l.SkuId, l.QtyOrdered))
                    .ToList(),
                now), ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await CompensateAsync();
            // Slot Version token: a concurrent checkout took the last seat.
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                409, "SLOT_FULL",
                "That delivery slot just filled; no order was placed. " +
                "Pick another slot.");
        }
        catch (DbUpdateException ex)
            when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            // Concurrent retry with the same idempotency key won the race.
            var raced = await FindReplayAsync(cmd.CustomerId, scopedKey, ct);
            if (raced is not null)
            {
                return StorefrontOutcome<StorefrontCheckoutResponse>.Ok(raced);
            }

            await CompensateAsync();
            return StorefrontOutcome<StorefrontCheckoutResponse>.Fail(
                409, "CONFLICT",
                "Checkout conflicted with a concurrent request; retry " +
                "with the same idempotencyKey.");
        }

        return StorefrontOutcome<StorefrontCheckoutResponse>.Ok(
            BuildResponse(order, p.Lines, p.Slot, replay: false));
    }

    private async Task<StorefrontCheckoutResponse?> FindReplayAsync(
        Guid customerId, string scopedKey, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(
            o => o.IdempotencyKey == scopedKey && o.CustomerId == customerId,
            ct);
        if (order is null)
        {
            return null;
        }

        var orderLines = await db.OrderLines.AsNoTracking()
            .Where(l => l.OrderId == order.Id)
            .OrderBy(l => l.CreatedAt).ThenBy(l => l.Id)
            .ToListAsync(ct);
        var lines = orderLines.Select(l => new StorefrontCheckoutLineResponse(
            l.SkuId, l.QtyOrdered, l.UnitPrice, l.TaxRatePercent ?? 0m,
            StorefrontCheckoutMath.Round(l.LineTotal),
            StorefrontCheckoutMath.LineTax(
                l.LineTotal, l.TaxRatePercent ?? 0m))).ToList();
        Domain.DeliverySlot? slot = null;
        if (order.DeliverySlotId.HasValue)
        {
            slot = await db.DeliverySlots.AsNoTracking().FirstOrDefaultAsync(
                s => s.Id == order.DeliverySlotId.Value, ct);
        }

        return BuildResponse(order, lines, slot, replay: true);
    }

    private static StorefrontCheckoutResponse BuildResponse(
        Domain.Order order, IReadOnlyList<StorefrontCheckoutLineResponse> lines,
        Domain.DeliverySlot? slot, bool replay)
    {
        var (subtotal, taxTotal) = StorefrontCheckoutMath.Totals(lines);
        var deliveryTotal = StorefrontCheckoutMath.Round(
            order.DeliveryCharge + order.CodFee);
        return new StorefrontCheckoutResponse(
            order.Id, order.OrderNumber, order.Status, lines,
            subtotal, taxTotal, deliveryTotal, order.CodFee,
            order.LoyaltyDiscount,
            StorefrontCheckoutMath.Round(order.TotalAmount), "INR",
            slot is null ? null : StorefrontDeliverySlotResponse.From(slot),
            Domain.Order.Cod, order.CreatedAt, replay);
    }
}

public sealed class GetStorefrontDeliverySlotsQueryHandler(IOrdersDbContext db)
    : IRequestHandler<GetStorefrontDeliverySlotsQuery,
        StorefrontOutcome<StorefrontDeliverySlotsResponse>>
{
    public async Task<StorefrontOutcome<StorefrontDeliverySlotsResponse>> Handle(
        GetStorefrontDeliverySlotsQuery query, CancellationToken ct)
    {
        if (query.QueryTenantId.HasValue
            && query.QueryTenantId.Value != query.TenantId)
        {
            return StorefrontOutcome<StorefrontDeliverySlotsResponse>.Fail(
                422, "TENANT_MISMATCH",
                "tenantId does not match the customer token tenant.");
        }

        if (query.StoreId == Guid.Empty
            || string.IsNullOrWhiteSpace(query.Pincode))
        {
            return StorefrontOutcome<StorefrontDeliverySlotsResponse>.Fail(
                422, "VALIDATION", "storeId and pincode are required.");
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var date = query.Date ?? today;
        if (date > today.AddDays(30))
        {
            return StorefrontOutcome<StorefrontDeliverySlotsResponse>.Fail(
                422, "VALIDATION",
                "Delivery slots are available up to 30 days ahead.");
        }

        var pincode = query.Pincode.Trim();
        var serviceable = await db.ServiceableAreas.AsNoTracking().AnyAsync(
            a => a.Pincode == pincode && a.IsActive
                && (a.StoreId == null || a.StoreId == query.StoreId), ct);
        var slots = await db.DeliverySlots.AsNoTracking()
            .Where(s => s.SlotDate == date && s.IsActive
                && (s.StoreId == null || s.StoreId == query.StoreId))
            .OrderBy(s => s.StartTime).ThenBy(s => s.Id)
            .ToListAsync(ct);
        var rule = await db.DeliveryChargeRules.AsNoTracking()
            .Where(r => r.IsActive)
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            .FirstOrDefaultAsync(ct);

        // Charge here is the rule's flat charge + COD fee before any
        // free-above threshold; the quote endpoint is the authority for
        // the final charge on a real cart.
        return StorefrontOutcome<StorefrontDeliverySlotsResponse>.Ok(
            new StorefrontDeliverySlotsResponse(
                serviceable,
                rule is null ? null
                    : StorefrontCheckoutMath.Round(rule.FlatCharge + rule.CodFee),
                rule?.CodFee, rule?.FreeAboveAmount, "INR",
                slots.Select(StorefrontDeliverySlotResponse.From).ToList()));
    }
}

public sealed class CancelStorefrontOrderCommandHandler(
    IOrdersDbContext db, IOutboxWriter outbox)
    : IRequestHandler<CancelStorefrontOrderCommand,
        StorefrontOutcome<StorefrontCancelResponse>>
{
    public async Task<StorefrontOutcome<StorefrontCancelResponse>> Handle(
        CancelStorefrontOrderCommand cmd, CancellationToken ct)
    {
        var order = await db.Orders.FirstOrDefaultAsync(
            o => o.Id == cmd.OrderId && o.CustomerId == cmd.CustomerId, ct);
        if (order is null)
        {
            return StorefrontOutcome<StorefrontCancelResponse>.Fail(
                404, "ORDER_NOT_FOUND", "Order was not found.");
        }

        if (order.Status == Domain.Order.Cancelled)
        {
            // Idempotent: already cancelled, no second release/event.
            return StorefrontOutcome<StorefrontCancelResponse>.Ok(
                new StorefrontCancelResponse(
                    order.Id, order.OrderNumber, order.Status));
        }

        if (order.Status is not (Domain.Order.Draft or Domain.Order.Confirmed
                or Domain.Order.Allocated or Domain.Order.PartiallyAllocated))
        {
            return StorefrontOutcome<StorefrontCancelResponse>.Fail(
                409, "ORDER_NOT_CANCELLABLE",
                $"Order is {order.Status} and can no longer be cancelled " +
                "online; contact the store.");
        }

        var wasConfirmed = order.Status != Domain.Order.Draft;
        var cancelled = order.Cancel();
        if (cancelled.IsFailure)
        {
            return StorefrontOutcome<StorefrontCancelResponse>.Fail(
                409, "ORDER_NOT_CANCELLABLE", cancelled.Error!.Message);
        }

        // Slot seat was booked at confirm; release it on cancel.
        if (wasConfirmed && order.DeliverySlotId.HasValue)
        {
            var slot = await db.DeliverySlots.FirstOrDefaultAsync(
                s => s.Id == order.DeliverySlotId.Value, ct);
            slot?.Release();
        }

        var lines = await db.OrderLines.AsNoTracking()
            .Where(l => l.OrderId == order.Id).ToListAsync(ct);
        // Existing release leg (L4): Inventory releases the reservation.
        await outbox.AddAsync("Order", order.Id, nameof(OrderCancelled),
            new OrderCancelled(cmd.TenantId, order.Id, order.OrderNumber,
                null, wasConfirmed,
                lines.Select(l => new OrderLineItem(l.SkuId, l.QtyOrdered))
                    .ToList(),
                DateTimeOffset.UtcNow, order.CustomerId, order.LoyaltyPointsRedeemed), ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StorefrontOutcome<StorefrontCancelResponse>.Fail(
                409, "CONFLICT",
                "Order changed concurrently; refresh and retry.");
        }

        return StorefrontOutcome<StorefrontCancelResponse>.Ok(
            new StorefrontCancelResponse(
                order.Id, order.OrderNumber, order.Status));
    }
}

public sealed class ReorderStorefrontOrderCommandHandler(
    IOrdersDbContext db, IStorefrontCheckoutAuthority authority)
    : IRequestHandler<ReorderStorefrontOrderCommand,
        StorefrontOutcome<StorefrontReorderResponse>>
{
    public async Task<StorefrontOutcome<StorefrontReorderResponse>> Handle(
        ReorderStorefrontOrderCommand cmd, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(
            o => o.Id == cmd.OrderId && o.CustomerId == cmd.CustomerId, ct);
        if (order is null)
        {
            return StorefrontOutcome<StorefrontReorderResponse>.Fail(
                404, "ORDER_NOT_FOUND", "Order was not found.");
        }

        if (!order.StoreId.HasValue || order.StoreId.Value == Guid.Empty)
        {
            return StorefrontOutcome<StorefrontReorderResponse>.Fail(
                422, "STORE_UNKNOWN",
                "This order has no fulfilling store to reorder from.");
        }

        var orderLines = await db.OrderLines.AsNoTracking()
            .Where(l => l.OrderId == order.Id)
            .OrderBy(l => l.CreatedAt).ThenBy(l => l.Id)
            .ToListAsync(ct);
        var merged = orderLines
            .GroupBy(l => l.SkuId)
            .Select(g => (SkuId: g.Key, Quantity: g.Sum(l => l.QtyOrdered)))
            .ToList();

        var authorityResult = await authority.ResolveLinesAsync(
            cmd.TenantId, order.StoreId.Value,
            merged.Select(m => m.SkuId).ToList(), ct);
        if (authorityResult.IsFailure)
        {
            return StorefrontOutcome<StorefrontReorderResponse>.Fail(
                503, "AUTHORITY_UNAVAILABLE",
                "Current prices and availability could not be verified.");
        }

        var bySku = authorityResult.Value!.ToDictionary(a => a.SkuId);
        var lines = new List<StorefrontReorderLine>();
        var errors = new List<StorefrontLineError>();
        var priced = new List<StorefrontCheckoutLineResponse>();
        foreach (var (skuId, quantity) in merged)
        {
            var resolved = bySku.TryGetValue(skuId, out var found) ? found : null;
            var available = resolved is { Listed: true }
                && resolved.UnitPrice is > 0
                && resolved.TaxPercent is not null
                && quantity <= resolved.Atp;
            if (resolved is null || !resolved.Listed)
            {
                errors.Add(new StorefrontLineError(skuId, "SKU_NOT_AVAILABLE",
                    "This product is no longer available.", 0m));
            }
            else if (resolved.UnitPrice is null or <= 0)
            {
                errors.Add(new StorefrontLineError(skuId, "PRICE_UNAVAILABLE",
                    "No selling price is published for this product.", null));
            }
            else if (resolved.TaxPercent is null)
            {
                errors.Add(new StorefrontLineError(skuId, "TAX_UNAVAILABLE",
                    "GST rate is not configured for this product.", null));
            }
            else if (quantity > resolved.Atp)
            {
                errors.Add(new StorefrontLineError(skuId, "INSUFFICIENT_STOCK",
                    $"Only {resolved.Atp} available at this store.",
                    resolved.Atp));
            }

            decimal? lineTotal = resolved?.UnitPrice is > 0
                ? StorefrontCheckoutMath.Round(
                    resolved.UnitPrice.Value * quantity)
                : null;
            lines.Add(new StorefrontReorderLine(
                skuId, quantity, resolved?.UnitPrice, resolved?.TaxPercent,
                lineTotal, resolved?.Atp ?? 0m, available));
            if (lineTotal.HasValue && resolved?.TaxPercent is { } taxPercent)
            {
                priced.Add(new StorefrontCheckoutLineResponse(
                    skuId, quantity, resolved.UnitPrice!.Value, taxPercent,
                    lineTotal.Value,
                    StorefrontCheckoutMath.LineTax(lineTotal.Value, taxPercent)));
            }
        }

        var (subtotal, taxTotal) = StorefrontCheckoutMath.Totals(priced);
        return StorefrontOutcome<StorefrontReorderResponse>.Ok(
            new StorefrontReorderResponse(
                order.Id, order.StoreId, lines, subtotal, taxTotal, "INR",
                errors.Count == 0, errors));
    }
}
