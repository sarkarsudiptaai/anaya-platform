using Anaya.Shared.Kernel;

namespace Anaya.Inventory.Domain;

/// <summary>
/// Current stock per product per store, projected from the ledger — never
/// edited in place except through the guarded methods below, which always run
/// alongside a ledger row written in the same transaction.
///
/// ATP (available to promise) is
/// <c>Physical − Reserved − Allocated − Quarantined</c>; in-transit stock is
/// never promised. <c>AvailableQty</c> is a database-generated column
/// (physical − reserved − allocated − quarantined) — the DbContext must map it
/// as computed, and no code ever assigns it.
///
/// Reservations, allocations and quarantine are HOLDS on physical stock, not
/// movements: they change the buckets, never the ledger. Only physical
/// removal goes through <c>Issue</c>, and it can only take uncommitted stock —
/// a reservation is consumed through <c>ConsumeReserved</c>, an allocation
/// through <c>CompleteAllocated</c>, so a hold can never be silently broken.
/// Negative stock is disallowed (Gate G1): no method can take any bucket
/// below zero, and physical stock can never go below zero.
/// </summary>
public sealed class StockBalance : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References catalog.skus; no FK across services.</summary>
    public Guid SkuId { get; private set; }
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid StoreId { get; private set; }
    public decimal PhysicalQty { get; private set; }
    public decimal ReservedQty { get; private set; }
    public decimal AllocatedQty { get; private set; }
    public decimal QuarantinedQty { get; private set; }
    /// <summary>Slice 8 (S-E8.2): dispatched to this store, not yet received. Never in ATP.</summary>
    public decimal InTransitQty { get; private set; }
    /// <summary>Database-generated: physical − reserved − allocated − quarantined. Never set in code.</summary>
    public decimal AvailableQty { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private StockBalance()
    {
    }

    private StockBalance(Guid skuId, Guid storeId)
    {
        Id = Guid.NewGuid();
        SkuId = skuId;
        StoreId = storeId;
    }

    /// <summary>Creates the zero balance for a (SKU, store) pair on first movement.</summary>
    public static Result<StockBalance> Create(Guid skuId, Guid storeId)
    {
        if (skuId == Guid.Empty)
        {
            return Result<StockBalance>.Failure(Errors.Validation("SkuId is required."));
        }

        if (storeId == Guid.Empty)
        {
            return Result<StockBalance>.Failure(Errors.Validation("StoreId is required."));
        }

        return Result<StockBalance>.Success(new StockBalance(skuId, storeId));
    }

    /// <summary>Available to promise, computed from the buckets (mirrors the generated column).</summary>
    public decimal Available() => PhysicalQty - ReservedQty - AllocatedQty - QuarantinedQty;

    /// <summary>Physical stock arrives (goods receipt, production receipt, transfer in).</summary>
    public Result Receive(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        PhysicalQty += qty;
        return Result.Success();
    }

    /// <summary>
    /// Physical stock leaves from uncommitted stock (raw-material issue,
    /// transfer out, disposal). Fails when the quantity exceeds what is
    /// available — reserved, allocated and quarantined stock cannot be taken
    /// this way.
    /// </summary>
    public Result Issue(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (qty > Available())
        {
            return Result.Failure(Errors.Validation(
                $"Cannot issue {qty}: only {Available()} is available (physical {PhysicalQty}, " +
                $"reserved {ReservedQty}, allocated {AllocatedQty}, quarantined {QuarantinedQty})."));
        }

        PhysicalQty -= qty;
        return Result.Success();
    }

    /// <summary>Applies a signed correction to physical stock (cycle count, approved adjustment).</summary>
    public Result Adjust(decimal qtyDelta)
    {
        if (qtyDelta == 0)
        {
            return Result.Failure(Errors.Validation("QtyDelta must not be zero."));
        }

        if (PhysicalQty + qtyDelta < 0)
        {
            return Result.Failure(Errors.Validation(
                $"Adjustment of {qtyDelta} would take physical stock below zero (current {PhysicalQty})."));
        }

        PhysicalQty += qtyDelta;
        return Result.Success();
    }

    /// <summary>Holds stock for a sale or order. First confirmed reservation wins — the caller checks ATP before calling.</summary>
    public Result Reserve(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (qty > Available())
        {
            return Result.Failure(Errors.Validation(
                $"Cannot reserve {qty}: only {Available()} is available."));
        }

        ReservedQty += qty;
        return Result.Success();
    }

    public Result ReleaseReserved(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (qty > ReservedQty)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot release {qty}: only {ReservedQty} is reserved."));
        }

        ReservedQty -= qty;
        return Result.Success();
    }

    /// <summary>A reservation is consumed by the sale: the hold lifts and the stock leaves physically.</summary>
    public Result ConsumeReserved(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (qty > ReservedQty)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot consume {qty}: only {ReservedQty} is reserved."));
        }

        ReservedQty -= qty;
        PhysicalQty -= qty;
        return Result.Success();
    }

    /// <summary>Commits stock to a store or channel (allocation approval).</summary>
    public Result Allocate(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (qty > Available())
        {
            return Result.Failure(Errors.Validation(
                $"Cannot allocate {qty}: only {Available()} is available."));
        }

        AllocatedQty += qty;
        return Result.Success();
    }

    public Result ReleaseAllocated(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (qty > AllocatedQty)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot release {qty}: only {AllocatedQty} is allocated."));
        }

        AllocatedQty -= qty;
        return Result.Success();
    }

    /// <summary>An approved allocation ships: the hold lifts and the stock leaves physically.</summary>
    public Result CompleteAllocated(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (qty > AllocatedQty)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot complete {qty}: only {AllocatedQty} is allocated."));
        }

        AllocatedQty -= qty;
        PhysicalQty -= qty;
        return Result.Success();
    }

    public Result AddInTransit(decimal qty)
    {
        if (qty <= 0) return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        InTransitQty += qty; return Result.Success();
    }
    /// <summary>Receipt confirmation: in-transit converts to physical (caller posts ledger).</summary>
    public Result ReceiveFromTransit(decimal qty)
    {
        if (qty <= 0) return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        if (qty > InTransitQty) return Result.Failure(Errors.Validation(
            $"Cannot receive {qty} from transit: only {InTransitQty} is in transit to this store."));
        InTransitQty -= qty; PhysicalQty += qty; return Result.Success();
    }
    /// <summary>Variance write-off of short/over in-transit remainder (approved variance).</summary>
    public Result WriteOffInTransit(decimal qty)
    {
        if (qty <= 0 || qty > InTransitQty) return Result.Failure(Errors.Validation("Cannot write off more than in-transit qty."));
        InTransitQty -= qty; return Result.Success();
    }

    /// <summary>Holds stock aside for inspection (returned or damaged goods).</summary>
    public Result Quarantine(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (qty > Available())
        {
            return Result.Failure(Errors.Validation(
                $"Cannot quarantine {qty}: only {Available()} is available."));
        }

        QuarantinedQty += qty;
        return Result.Success();
    }

    public Result ReleaseQuarantined(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (qty > QuarantinedQty)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot release {qty}: only {QuarantinedQty} is quarantined."));
        }

        QuarantinedQty -= qty;
        return Result.Success();
    }

    /// <summary>Quarantined stock is disposed of: the hold lifts and the stock leaves physically.</summary>
    public Result DisposeQuarantined(decimal qty)
    {
        if (qty <= 0)
        {
            return Result.Failure(Errors.Validation("Qty must be greater than zero."));
        }

        if (qty > QuarantinedQty)
        {
            return Result.Failure(Errors.Validation(
                $"Cannot dispose {qty}: only {QuarantinedQty} is quarantined."));
        }

        QuarantinedQty -= qty;
        PhysicalQty -= qty;
        return Result.Success();
    }
}
