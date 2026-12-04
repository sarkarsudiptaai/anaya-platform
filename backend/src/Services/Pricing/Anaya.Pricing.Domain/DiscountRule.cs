using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Domain;

/// <summary>A standing discount rule, either a percentage or a flat amount, with a cap.</summary>
public sealed class DiscountRule : IAuditable
{
    public const string Percent = "PERCENT";
    public const string Flat = "FLAT";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string DiscountType { get; private set; } = Percent;
    public decimal Value { get; private set; }
    public decimal? MaxDiscountAmount { get; private set; }
    public DateOnly? ValidFrom { get; private set; }
    public DateOnly? ValidTo { get; private set; }
    public string Status { get; private set; } = "DRAFT";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private DiscountRule()
    {
            }

    private DiscountRule(string code, string name, string discountType, decimal value,
        decimal? maxDiscountAmount, DateOnly? validFrom, DateOnly? validTo)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        DiscountType = discountType;
        Value = value;
        MaxDiscountAmount = maxDiscountAmount;
        ValidFrom = validFrom;
        ValidTo = validTo;
    }

    public static Result<DiscountRule> Create(string code, string name, string discountType,
        decimal value, decimal? maxDiscountAmount, DateOnly? validFrom, DateOnly? validTo)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<DiscountRule>.Failure(Errors.Validation("Discount rule code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<DiscountRule>.Failure(Errors.Validation("Discount rule name is required."));
        }

        var check = ValidateValue(discountType, value, maxDiscountAmount);
        if (check.IsFailure)
        {
            return Result<DiscountRule>.Failure(check.Error!);
        }

        if (validFrom.HasValue && validTo.HasValue && validTo < validFrom)
        {
            return Result<DiscountRule>.Failure(Errors.Validation("ValidTo must not be before ValidFrom."));
        }

        return Result<DiscountRule>.Success(new DiscountRule(code.Trim(), name.Trim(),
            discountType.Trim().ToUpperInvariant(), value, maxDiscountAmount, validFrom, validTo));
    }

    /// <summary>Discount on a selling price, capped when a cap is set. Never negative.</summary>
    public decimal DiscountOn(decimal sellingPrice)
    {
        var discount = DiscountType == Percent
            ? sellingPrice * Value / 100m
            : Value;
        if (MaxDiscountAmount.HasValue && discount > MaxDiscountAmount.Value)
        {
            discount = MaxDiscountAmount.Value;
        }

        return discount < 0 ? 0 : discount > sellingPrice ? sellingPrice : discount;
    }

    public Result Activate()
    {
        if (Status == "ARCHIVED")
        {
            return Result.Failure(Errors.Validation("An archived discount rule cannot be activated."));
        }

        Status = "ACTIVE";
        return Result.Success();
    }

    public void Archive() => Status = "ARCHIVED";

    internal static Result ValidateValue(string discountType, decimal value, decimal? maxDiscountAmount)
    {
        var normalized = discountType.Trim().ToUpperInvariant();
        if (normalized is not (Percent or Flat))
        {
            return Result.Failure(Errors.Validation("DiscountType must be PERCENT or FLAT."));
        }

        if (normalized == Percent && (value <= 0 || value > 100))
        {
            return Result.Failure(Errors.Validation("A PERCENT discount must be greater than 0 and at most 100."));
        }

        if (normalized == Flat && value <= 0)
        {
            return Result.Failure(Errors.Validation("A FLAT discount must be greater than zero."));
        }

        if (maxDiscountAmount is < 0)
        {
            return Result.Failure(Errors.Validation("Max discount amount must not be negative."));
        }

        return Result.Success();
    }
}
