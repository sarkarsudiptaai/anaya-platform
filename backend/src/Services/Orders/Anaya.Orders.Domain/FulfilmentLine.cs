using Anaya.Shared.Kernel;

namespace Anaya.Orders.Domain;

/// <summary>
/// Which order lines, and how much of each, a fulfilment covers. Junction
/// table: id, FKs, tenant and created date only — no audit columns, so this
/// is the one Orders entity that is NOT <c>IAuditable</c> (it implements
/// <c>IHasTenant</c> + <c>IHasCreatedAt</c> only, matching the DDL).
/// </summary>
public sealed class FulfilmentLine : IHasTenant, IHasCreatedAt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References fulfilments; in-service FK.</summary>
    public Guid FulfilmentId { get; private set; }
    /// <summary>References order_lines; in-service FK.</summary>
    public Guid OrderLineId { get; private set; }
    public decimal Qty { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }

    // EF Core.
    private FulfilmentLine()
    {
    }

    private FulfilmentLine(Guid fulfilmentId, Guid orderLineId, decimal qty)
    {
        Id = Guid.NewGuid();
        FulfilmentId = fulfilmentId;
        OrderLineId = orderLineId;
        Qty = qty;
    }

    public static Result<FulfilmentLine> Create(Guid fulfilmentId, Guid orderLineId,
        decimal qty)
    {
        if (fulfilmentId == Guid.Empty)
        {
            return Result<FulfilmentLine>.Failure(Errors.Validation(
                "FulfilmentId is required."));
        }

        if (orderLineId == Guid.Empty)
        {
            return Result<FulfilmentLine>.Failure(Errors.Validation(
                "OrderLineId is required."));
        }

        if (qty <= 0)
        {
            return Result<FulfilmentLine>.Failure(Errors.Validation(
                "Qty must be greater than zero."));
        }

        return Result<FulfilmentLine>.Success(new FulfilmentLine(fulfilmentId, orderLineId,
            qty));
    }
}
