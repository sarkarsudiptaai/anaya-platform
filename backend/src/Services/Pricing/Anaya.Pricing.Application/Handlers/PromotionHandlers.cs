using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Pricing.Application;

/// <summary>Discount rules, promotions and their SKUs.</summary>
public sealed class CreateDiscountRuleHandler(IDiscountRuleRepository rules, IPricingUnitOfWork uow)
    : IRequestHandler<CreateDiscountRuleCommand, Result<DiscountRuleResponse>>
{
    public async Task<Result<DiscountRuleResponse>> Handle(CreateDiscountRuleCommand command, CancellationToken ct)
    {
        if (await rules.ExistsAsync(r => r.Code == command.Code.Trim(), ct))
        {
            return Result<DiscountRuleResponse>.Failure(Errors.Conflict($"Discount rule code '{command.Code}' already exists."));
        }

        var created = Domain.DiscountRule.Create(command.Code, command.Name, command.DiscountType, command.Value,
            command.MaxDiscountAmount, command.ValidFrom, command.ValidTo);
        if (created.IsFailure) return Result<DiscountRuleResponse>.Failure(created.Error!);
        rules.Add(created.Value!);
        await uow.SaveChangesAsync(ct);
        return Result<DiscountRuleResponse>.Success(DiscountRuleResponse.From(created.Value!));
    }
}

public sealed class ActivateDiscountRuleHandler(IDiscountRuleRepository rules, IPricingUnitOfWork uow)
    : IRequestHandler<ActivateDiscountRuleCommand, Result<DiscountRuleResponse>>
{
    public async Task<Result<DiscountRuleResponse>> Handle(ActivateDiscountRuleCommand command, CancellationToken ct)
    {
        var rule = await rules.GetByIdAsync(command.DiscountRuleId, ct);
        if (rule is null) return Result<DiscountRuleResponse>.Failure(Errors.NotFound($"Discount rule {command.DiscountRuleId} was not found."));
        var activated = rule.Activate();
        if (activated.IsFailure) return Result<DiscountRuleResponse>.Failure(activated.Error!);
        await uow.SaveChangesAsync(ct);
        return Result<DiscountRuleResponse>.Success(DiscountRuleResponse.From(rule));
    }
}

public sealed class CreatePromotionHandler(
    IPromotionRepository promotions, IPricingUnitOfWork uow, ITenantProvider tenant, IOutboxWriter outbox)
    : IRequestHandler<CreatePromotionCommand, Result<PromotionResponse>>
{
    public async Task<Result<PromotionResponse>> Handle(CreatePromotionCommand command, CancellationToken ct)
    {
        if (await promotions.ExistsAsync(p => p.Code == command.Code.Trim(), ct))
        {
            return Result<PromotionResponse>.Failure(Errors.Conflict($"Promotion code '{command.Code}' already exists."));
        }

        var created = Domain.Promotion.Create(command.Code, command.Name, command.PromotionType, command.StartsAt, command.EndsAt);
        if (created.IsFailure) return Result<PromotionResponse>.Failure(created.Error!);
        var promotion = created.Value!;
        var ruleFields = promotion.SetRuleFields(command.PercentOff, command.ThresholdAmount,
            command.AmountOff, command.BuyQty, command.GetQty, command.RuleSkuId, command.Stackable);
        if (ruleFields.IsFailure) return Result<PromotionResponse>.Failure(ruleFields.Error!);
        promotions.Add(promotion);
        await outbox.AddAsync("Promotion", promotion.Id, nameof(PricingPromotionCreated),
            new PricingPromotionCreated(tenant.TenantId, promotion.Id, promotion.Code, DateTimeOffset.UtcNow,
                promotion.Name, promotion.PromotionType, promotion.StartsAt, promotion.EndsAt,
                promotion.Status, promotion.PercentOff, promotion.ThresholdAmount,
                promotion.AmountOff, promotion.BuyQty, promotion.GetQty,
                promotion.RuleSkuId, promotion.Stackable), ct);
        await uow.SaveChangesAsync(ct);
        return Result<PromotionResponse>.Success(PromotionResponse.From(promotion));
    }
}

public sealed class ActivatePromotionHandler(IPromotionRepository promotions, IPricingUnitOfWork uow)
    : IRequestHandler<ActivatePromotionCommand, Result<PromotionResponse>>
{
    public async Task<Result<PromotionResponse>> Handle(ActivatePromotionCommand command, CancellationToken ct)
    {
        var promotion = await promotions.GetByIdAsync(command.PromotionId, ct);
        if (promotion is null) return Result<PromotionResponse>.Failure(Errors.NotFound($"Promotion {command.PromotionId} was not found."));
        var activated = promotion.Activate();
        if (activated.IsFailure) return Result<PromotionResponse>.Failure(activated.Error!);
        await uow.SaveChangesAsync(ct);
        return Result<PromotionResponse>.Success(PromotionResponse.From(promotion));
    }
}

public sealed class EndPromotionHandler(IPromotionRepository promotions, IPricingUnitOfWork uow)
    : IRequestHandler<EndPromotionCommand, Result<PromotionResponse>>
{
    public async Task<Result<PromotionResponse>> Handle(EndPromotionCommand command, CancellationToken ct)
    {
        var promotion = await promotions.GetByIdAsync(command.PromotionId, ct);
        if (promotion is null) return Result<PromotionResponse>.Failure(Errors.NotFound($"Promotion {command.PromotionId} was not found."));
        promotion.End();
        await uow.SaveChangesAsync(ct);
        return Result<PromotionResponse>.Success(PromotionResponse.From(promotion));
    }
}

public sealed class CancelPromotionHandler(IPromotionRepository promotions, IPricingUnitOfWork uow)
    : IRequestHandler<CancelPromotionCommand, Result<PromotionResponse>>
{
    public async Task<Result<PromotionResponse>> Handle(CancelPromotionCommand command, CancellationToken ct)
    {
        var promotion = await promotions.GetByIdAsync(command.PromotionId, ct);
        if (promotion is null) return Result<PromotionResponse>.Failure(Errors.NotFound($"Promotion {command.PromotionId} was not found."));
        promotion.Cancel();
        await uow.SaveChangesAsync(ct);
        return Result<PromotionResponse>.Success(PromotionResponse.From(promotion));
    }
}

public sealed class AddPromotionSkuHandler(
    IPromotionRepository promotions, IPromotionSkuRepository skus, IPricingUnitOfWork uow)
    : IRequestHandler<AddPromotionSkuCommand, Result<PromotionSkuResponse>>
{
    public async Task<Result<PromotionSkuResponse>> Handle(AddPromotionSkuCommand command, CancellationToken ct)
    {
        if (await promotions.GetByIdAsync(command.PromotionId, ct) is null)
        {
            return Result<PromotionSkuResponse>.Failure(Errors.NotFound($"Promotion {command.PromotionId} was not found."));
        }

        if (await skus.ExistsAsync(s => s.PromotionId == command.PromotionId && s.SkuId == command.SkuId, ct))
        {
            return Result<PromotionSkuResponse>.Failure(Errors.Conflict("This SKU is already in the promotion."));
        }

        var created = Domain.PromotionSku.Create(command.PromotionId, command.SkuId, command.DiscountType, command.Value);
        if (created.IsFailure) return Result<PromotionSkuResponse>.Failure(created.Error!);
        skus.Add(created.Value!);
        await uow.SaveChangesAsync(ct);
        return Result<PromotionSkuResponse>.Success(PromotionSkuResponse.From(created.Value!));
    }
}

public sealed class ListDiscountRulesHandler(IDiscountRuleRepository rules)
    : IRequestHandler<ListDiscountRulesQuery, Result<PagedResult<DiscountRuleResponse>>>
{
    public async Task<Result<PagedResult<DiscountRuleResponse>>> Handle(ListDiscountRulesQuery query, CancellationToken ct)
    {
        var page = await rules.ListAsync(null, query.Pagination, ct);
        return Result<PagedResult<DiscountRuleResponse>>.Success(new PagedResult<DiscountRuleResponse>(
            page.Items.Select(DiscountRuleResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public sealed class ListPromotionsHandler(IPromotionRepository promotions)
    : IRequestHandler<ListPromotionsQuery, Result<PagedResult<PromotionResponse>>>
{
    public async Task<Result<PagedResult<PromotionResponse>>> Handle(ListPromotionsQuery query, CancellationToken ct)
    {
        var page = await promotions.ListAsync(null, query.Pagination, ct);
        return Result<PagedResult<PromotionResponse>>.Success(new PagedResult<PromotionResponse>(
            page.Items.Select(PromotionResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public sealed class ListPromotionSkusHandler(IPromotionSkuRepository skus)
    : IRequestHandler<ListPromotionSkusQuery, Result<PagedResult<PromotionSkuResponse>>>
{
    public async Task<Result<PagedResult<PromotionSkuResponse>>> Handle(ListPromotionSkusQuery query, CancellationToken ct)
    {
        var page = await skus.ListAsync(s => s.PromotionId == query.PromotionId, query.Pagination, ct);
        return Result<PagedResult<PromotionSkuResponse>>.Success(new PagedResult<PromotionSkuResponse>(
            page.Items.Select(PromotionSkuResponse.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}
