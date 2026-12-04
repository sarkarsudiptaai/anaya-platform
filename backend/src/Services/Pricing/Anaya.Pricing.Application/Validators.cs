using FluentValidation;

namespace Anaya.Pricing.Application;

/// <summary>
/// FluentValidation validators, run by the MediatR ValidationBehavior
/// pipeline BEFORE any handler runs — validation before logic, enforced
/// once, not repeated in every handler. Shape and ranges only; existence
/// checks (does this price list / SKU exist?) stay in the handler.
/// </summary>
public sealed class CreatePriceListValidator : AbstractValidator<CreatePriceListCommand>
{
    public CreatePriceListValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Scope).NotEmpty()
            .Must(s => s.Trim().ToUpperInvariant() is "CENTRAL" or "STORE")
            .WithMessage("Scope must be CENTRAL or STORE.");
        RuleFor(x => x.StoreId).NotNull()
            .When(x => x.Scope.Trim().ToUpperInvariant() == "STORE")
            .WithMessage("A STORE price list needs a store id.");
        RuleFor(x => x.EffectiveTo).GreaterThanOrEqualTo(x => x.EffectiveFrom)
            .When(x => x.EffectiveFrom.HasValue && x.EffectiveTo.HasValue);
    }
}

public sealed class SetPriceValidator : AbstractValidator<SetPriceCommand>
{
    public SetPriceValidator()
    {
        RuleFor(x => x.PriceListId).NotEmpty();
        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.SellingPrice).GreaterThan(0);
        RuleFor(x => x.Mrp).GreaterThan(0).When(x => x.Mrp.HasValue);
        RuleFor(x => x.SellingPrice).LessThanOrEqualTo(x => x.Mrp!.Value)
            .When(x => x.Mrp.HasValue)
            .WithMessage("Selling price must not exceed MRP.");
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom).When(x => x.ValidTo.HasValue);
    }
}

public sealed class CreateDiscountRuleValidator : AbstractValidator<CreateDiscountRuleCommand>
{
    public CreateDiscountRuleValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.DiscountType).NotEmpty()
            .Must(t => t.Trim().ToUpperInvariant() is "PERCENT" or "FLAT")
            .WithMessage("DiscountType must be PERCENT or FLAT.");
        RuleFor(x => x.Value).GreaterThan(0).LessThanOrEqualTo(100)
            .When(x => x.DiscountType.Trim().ToUpperInvariant() == "PERCENT")
            .WithMessage("A PERCENT discount must be greater than 0 and at most 100.");
        RuleFor(x => x.Value).GreaterThan(0)
            .When(x => x.DiscountType.Trim().ToUpperInvariant() == "FLAT");
        RuleFor(x => x.MaxDiscountAmount).GreaterThanOrEqualTo(0).When(x => x.MaxDiscountAmount.HasValue);
        RuleFor(x => x.ValidTo).GreaterThanOrEqualTo(x => x.ValidFrom)
            .When(x => x.ValidFrom.HasValue && x.ValidTo.HasValue);
    }
}

public sealed class CreatePromotionValidator : AbstractValidator<CreatePromotionCommand>
{
    public CreatePromotionValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.EndsAt).GreaterThanOrEqualTo(x => x.StartsAt)
            .When(x => x.StartsAt.HasValue && x.EndsAt.HasValue);
    }
}

public sealed class AddPromotionSkuValidator : AbstractValidator<AddPromotionSkuCommand>
{
    public AddPromotionSkuValidator()
    {
        RuleFor(x => x.PromotionId).NotEmpty();
        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.DiscountType).NotEmpty()
            .Must(t => t.Trim().ToUpperInvariant() is "PERCENT" or "FLAT")
            .WithMessage("DiscountType must be PERCENT or FLAT.");
        RuleFor(x => x.Value).GreaterThan(0).LessThanOrEqualTo(100)
            .When(x => x.DiscountType.Trim().ToUpperInvariant() == "PERCENT")
            .WithMessage("A PERCENT discount must be greater than 0 and at most 100.");
        RuleFor(x => x.Value).GreaterThan(0)
            .When(x => x.DiscountType.Trim().ToUpperInvariant() == "FLAT");
    }
}

public sealed class RequestPriceChangeValidator : AbstractValidator<RequestPriceChangeCommand>
{
    public RequestPriceChangeValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.NewPrice).GreaterThan(0);
    }
}

public sealed class ApprovePriceChangeValidator : AbstractValidator<ApprovePriceChangeCommand>
{
    public ApprovePriceChangeValidator()
    {
        RuleFor(x => x.RequestId).NotEmpty();
        RuleFor(x => x.ApproverId).NotEmpty().WithMessage("Approver identity is required.");
    }
}

public sealed class ApplyPriceChangeValidator : AbstractValidator<ApplyPriceChangeCommand>
{
    public ApplyPriceChangeValidator()
    {
        RuleFor(x => x.RequestId).NotEmpty();
        RuleFor(x => x.PriceListId).NotEmpty();
    }
}
