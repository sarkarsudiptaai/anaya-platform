using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Domain;

/// <summary>A time-limited offer running across chosen products.</summary>
public sealed class Promotion : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? PromotionType { get; private set; }
    public DateTimeOffset? StartsAt { get; private set; }
    public DateTimeOffset? EndsAt { get; private set; }
    public string Status { get; private set; } = "DRAFT";
    // Slice 11 (S-E9.7): rule fields published to the POS master pack so the
    // till applies the same stacking policy as the Pricing engine.
    public decimal? PercentOff { get; private set; }
    public decimal? ThresholdAmount { get; private set; }
    public decimal? AmountOff { get; private set; }
    public decimal? BuyQty { get; private set; }
    public decimal? GetQty { get; private set; }
    public Guid? RuleSkuId { get; private set; }
    public bool Stackable { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Promotion()
    {
            }

    private Promotion(string code, string name, string? promotionType,
        DateTimeOffset? startsAt, DateTimeOffset? endsAt)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        PromotionType = promotionType;
        StartsAt = startsAt;
        EndsAt = endsAt;
    }

    public static Result<Promotion> Create(string code, string name, string? promotionType,
        DateTimeOffset? startsAt, DateTimeOffset? endsAt)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Promotion>.Failure(Errors.Validation("Promotion code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Promotion>.Failure(Errors.Validation("Promotion name is required."));
        }

        if (startsAt.HasValue && endsAt.HasValue && endsAt < startsAt)
        {
            return Result<Promotion>.Failure(Errors.Validation("EndsAt must not be before StartsAt."));
        }

        var type = string.IsNullOrWhiteSpace(promotionType) ? null : promotionType.Trim();
        return Result<Promotion>.Success(new Promotion(code.Trim(), name.Trim(), type, startsAt, endsAt));
    }

    public bool IsActiveOn(DateTimeOffset at) =>
        Status == "ACTIVE"
        && (StartsAt is null || StartsAt <= at)
        && (EndsAt is null || EndsAt >= at);

    public Result Activate()
    {
        if (Status is "ENDED" or "CANCELLED")
        {
            return Result.Failure(Errors.Validation($"A {Status.ToLowerInvariant()} promotion cannot be activated."));
        }

        Status = "ACTIVE";
        return Result.Success();
    }

    public Result SetRuleFields(decimal? percentOff, decimal? thresholdAmount, decimal? amountOff,
        decimal? buyQty, decimal? getQty, Guid? ruleSkuId, bool stackable)
    {
        if (percentOff is <= 0 or > 100) return Result.Failure(Errors.Validation("PercentOff must be in (0,100]."));
        if (thresholdAmount is < 0 || amountOff is < 0 || buyQty is < 0 || getQty is < 0)
            return Result.Failure(Errors.Validation("Promotion rule fields cannot be negative."));
        PercentOff = percentOff; ThresholdAmount = thresholdAmount; AmountOff = amountOff;
        BuyQty = buyQty; GetQty = getQty; RuleSkuId = ruleSkuId; Stackable = stackable;
        return Result.Success();
    }

    public void End() => Status = "ENDED";

    public void Cancel() => Status = "CANCELLED";
}
