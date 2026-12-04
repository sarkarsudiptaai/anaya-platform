using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Domain;

/// <summary>A set of prices, either central for all stores or for one store.</summary>
public sealed class PriceList : IAuditable
{
    public const string Central = "CENTRAL";
    public const string Store = "STORE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Scope { get; private set; } = Central;
    public Guid? StoreId { get; private set; }
    public string Currency { get; private set; } = "INR";
    public string Status { get; private set; } = "DRAFT";
    public DateOnly? EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private PriceList()
    {
            }

    private PriceList(string code, string name, string scope, Guid? storeId, string currency,
        DateOnly? effectiveFrom, DateOnly? effectiveTo)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        Scope = scope;
        StoreId = storeId;
        Currency = currency;
        EffectiveFrom = effectiveFrom;
        EffectiveTo = effectiveTo;
    }

    public static Result<PriceList> Create(string code, string name, string scope, Guid? storeId,
        string? currency, DateOnly? effectiveFrom, DateOnly? effectiveTo)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<PriceList>.Failure(Errors.Validation("Price list code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<PriceList>.Failure(Errors.Validation("Price list name is required."));
        }

        var normalizedScope = scope.Trim().ToUpperInvariant();
        if (normalizedScope is not (Central or Store))
        {
            return Result<PriceList>.Failure(Errors.Validation("Scope must be CENTRAL or STORE."));
        }

        if (normalizedScope == Store && !storeId.HasValue)
        {
            return Result<PriceList>.Failure(Errors.Validation("A STORE price list needs a store id."));
        }

        if (effectiveFrom.HasValue && effectiveTo.HasValue && effectiveTo < effectiveFrom)
        {
            return Result<PriceList>.Failure(Errors.Validation("EffectiveTo must not be before EffectiveFrom."));
        }

        return Result<PriceList>.Success(new PriceList(code.Trim(), name.Trim(), normalizedScope,
            storeId, string.IsNullOrWhiteSpace(currency) ? "INR" : currency.Trim().ToUpperInvariant(),
            effectiveFrom, effectiveTo));
    }

    public Result Activate()
    {
        if (Status == "ARCHIVED")
        {
            return Result.Failure(Errors.Validation("An archived price list cannot be activated."));
        }

        Status = "ACTIVE";
        return Result.Success();
    }

    public void Archive() => Status = "ARCHIVED";
}
