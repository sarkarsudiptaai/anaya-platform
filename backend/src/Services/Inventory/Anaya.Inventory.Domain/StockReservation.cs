using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Domain;

/// <summary>
/// Stock held for a sale or order until it is completed or the hold runs out.
/// First confirmed reservation wins: a reservation is ACTIVE the moment it is
/// created (there is no pending state), and POS may not break another
/// channel's reservation — consumption is only ever against the owning
/// reservation. A reservation never moves physical stock on its own; the
/// balance's reserved bucket is the hold, and <c>Consume</c> is what finally
/// removes the stock physically.
/// </summary>
public sealed class StockReservation : IAuditable
{
    public const string Pos = "POS";
    public const string B2B = "B2B";
    public const string Oms = "OMS";

    public const string Active = "ACTIVE";
    public const string Released = "RELEASED";
    public const string Consumed = "CONSUMED";
    public const string Expired = "EXPIRED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid StoreId { get; private set; }
    public string SourceType { get; private set; } = string.Empty;
    public Guid SourceId { get; private set; }
    /// <summary>Original held quantity; never reduced by consumption.</summary>
    public decimal Qty { get; private set; }
    /// <summary>Quantity already consumed by partial dispatches (L5).</summary>
    public decimal QtyConsumed { get; private set; }
    /// <summary>Slice 8 (S-E8.8): quantity partially released back to available.</summary>
    public decimal QtyReleased { get; private set; }
    /// <summary>Hold still outstanding: Qty − QtyConsumed. Release/expire lift this, never Qty.</summary>
    public decimal RemainingQty => Qty - QtyConsumed - QtyReleased;
    /// <summary>Adopted TTL policy (reversible): POS minutes, OMS a day, B2B three days.</summary>
    public static TimeSpan DefaultTtl(string sourceType) => sourceType switch
    { Pos => TimeSpan.FromMinutes(30), Oms => TimeSpan.FromHours(24), _ => TimeSpan.FromHours(72) };
    public string Status { get; private set; } = Active;
    public DateTimeOffset? ExpiresAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private StockReservation()
    {
    }

    private StockReservation(Guid skuId, Guid storeId, string sourceType, Guid sourceId,
        decimal qty, DateTimeOffset? expiresAt)
    {
        Id = Guid.NewGuid();
        SkuId = skuId;
        StoreId = storeId;
        SourceType = sourceType;
        SourceId = sourceId;
        Qty = qty;
        ExpiresAt = expiresAt;
    }

    public static Result<StockReservation> Create(Guid skuId, Guid storeId, string sourceType,
        Guid sourceId, decimal qty, DateTimeOffset? expiresAt)
    {
        if (skuId == Guid.Empty)
        {
            return Result<StockReservation>.Failure(Errors.Validation("SkuId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<StockReservation>.Failure(Errors.Validation("StoreId is required."));
        }

        if (sourceType is not (Pos or B2B or Oms))
        {
            return Result<StockReservation>.Failure(Errors.Validation(
                "SourceType must be POS, B2B or OMS."));
        }

        if (sourceId == Guid.Empty)
        {
            return Result<StockReservation>.Failure(Errors.Validation("SourceId is required."));
        }

        if (qty <= 0)
        {
            return Result<StockReservation>.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (expiresAt.HasValue && expiresAt.Value <= DateTimeOffset.UtcNow)
        {
            return Result<StockReservation>.Failure(Errors.Validation(
                "ExpiresAt must be in the future."));
        }

        return Result<StockReservation>.Success(new StockReservation(skuId, storeId,
            sourceType, sourceId, qty, expiresAt));
    }

    public Result Release()
    {
        if (Status != Active)
        {
            return Result.Failure(Errors.Validation(
                $"Only an ACTIVE reservation can be released (current status: {Status})."));
        }

        Status = Released;
        return Result.Success();
    }

    /// <summary>Consumes the whole remaining hold.</summary>
    public Result Consume() => ConsumePartial(RemainingQty);

    /// <summary>
    /// Consumes part of the hold (split fulfilment dispatch, L5): Qty stays
    /// the original quantity, QtyConsumed accumulates, and the reservation
    /// stays ACTIVE until the remaining quantity reaches zero.
    /// </summary>
    public Result ConsumePartial(decimal qty)
    {
        if (Status != Active)
        {
            return Result.Failure(Errors.Validation(
                $"Only an ACTIVE reservation can be consumed (current status: {Status})."));
        }

        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (qty > RemainingQty)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot consume {qty}: only {RemainingQty} remains on this reservation " +
                $"(original {Qty}, already consumed {QtyConsumed})."));
        }

        QtyConsumed += qty;
        if (RemainingQty == 0)
        {
            Status = Consumed;
        }

        return Result.Success();
    }

    /// <summary>Partial release (S-E8.8): remainder stays ACTIVE until zero.</summary>
    public Result ReleasePartial(decimal qty)
    {
        if (Status != Active) return Result.Failure(Errors.Validation("Only an ACTIVE reservation can be partially released."));
        if (qty <= 0 || qty > RemainingQty) return Result.Failure(Errors.Validation(
            $"Cannot release {qty}: only {RemainingQty} remains held."));
        QtyReleased += qty;
        if (RemainingQty == 0) Status = Released;
        return Result.Success();
    }

    public Result Expire()
    {
        if (Status != Active)
        {
            return Result.Failure(Errors.Validation(
                $"Only an ACTIVE reservation can expire (current status: {Status})."));
        }

        Status = Expired;
        return Result.Success();
    }
}
