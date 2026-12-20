using Anaya.Pricing.Application.Cqrs;
using Anaya.Pricing.Domain;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Pricing.Application;

/// <summary>Slice 11 pricing rules engine API (S-E9.7): rule CRUD + whole-basket
/// quote/simulation with explain trace. Quote is read-only (simulation);
/// POS applies the same stacking policy from pack rule fields.</summary>
public sealed record PricingRuleResponse(Guid Id, string Code, string Name, string RuleType, int Priority,
    bool Stackable, string? ExclusivityGroup, Guid? SkuId, Guid? CategoryId, decimal? MinQty,
    decimal? ThresholdAmount, decimal Value, decimal? MaxDiscountAmount, decimal? BuyQty, decimal? GetQty,
    IReadOnlyList<Guid> BundleSkuIds, string? CouponCode, DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo, string Status)
{
    public static PricingRuleResponse From(PricingRule r) => new(r.Id, r.Code, r.Name, r.RuleType, r.Priority,
        r.Stackable, r.ExclusivityGroup, r.SkuId, r.CategoryId, r.MinQty, r.ThresholdAmount, r.Value,
        r.MaxDiscountAmount, r.BuyQty, r.GetQty, r.BundleSkuIds, r.CouponCode, r.ValidFrom, r.ValidTo, r.Status);
}

public sealed record CreatePricingRuleCommand(string Code, string Name, string RuleType, int Priority,
    bool Stackable, string? ExclusivityGroup, Guid? SkuId, Guid? CategoryId, decimal? MinQty,
    decimal? ThresholdAmount, decimal Value, decimal? MaxDiscountAmount, decimal? BuyQty, decimal? GetQty,
    IReadOnlyList<Guid>? BundleSkuIds, string? CouponCode, DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo,
    bool Activate) : ICommand<PricingRuleResponse>;
public sealed record ActivatePricingRuleCommand(Guid Id) : ICommand<PricingRuleResponse>;
public sealed record ArchivePricingRuleCommand(Guid Id) : ICommand<PricingRuleResponse>;
public sealed record ListPricingRulesQuery(PaginationParams Pagination) : IQuery<PagedResult<PricingRuleResponse>>;
public sealed record QuoteLineInput(Guid SkuId, Guid? CategoryId, decimal Qty, decimal UnitPrice);
public sealed record QuoteBasketCommand(IReadOnlyList<QuoteLineInput> Lines,
    IReadOnlyList<string>? CouponCodes, DateTimeOffset? AsOf) : ICommand<PriceQuote>;

public sealed class CreatePricingRuleHandler(IPricingRuleRepository rules, IPricingUnitOfWork uow)
    : IRequestHandler<CreatePricingRuleCommand, Result<PricingRuleResponse>>
{
    public async Task<Result<PricingRuleResponse>> Handle(CreatePricingRuleCommand cmd, CancellationToken ct)
    {
        if (await rules.ExistsAsync(r => r.Code == cmd.Code.Trim().ToUpperInvariant(), ct))
            return Result<PricingRuleResponse>.Failure(Errors.Conflict($"Pricing rule code '{cmd.Code}' already exists."));
        var created = PricingRule.Create(cmd.Code, cmd.Name, cmd.RuleType, cmd.Priority, cmd.Stackable,
            cmd.ExclusivityGroup, cmd.SkuId, cmd.CategoryId, cmd.MinQty, cmd.ThresholdAmount, cmd.Value,
            cmd.MaxDiscountAmount, cmd.BuyQty, cmd.GetQty, cmd.BundleSkuIds, cmd.CouponCode,
            cmd.ValidFrom, cmd.ValidTo);
        if (created.IsFailure) return Result<PricingRuleResponse>.Failure(created.Error!);
        if (cmd.Activate) created.Value!.Activate();
        rules.Add(created.Value!);
        await uow.SaveChangesAsync(ct);
        return Result<PricingRuleResponse>.Success(PricingRuleResponse.From(created.Value!));
    }
}

public sealed class ActivatePricingRuleHandler(IPricingRuleRepository rules, IPricingUnitOfWork uow)
    : IRequestHandler<ActivatePricingRuleCommand, Result<PricingRuleResponse>>
{
    public async Task<Result<PricingRuleResponse>> Handle(ActivatePricingRuleCommand cmd, CancellationToken ct)
    {
        var rule = await rules.GetByIdAsync(cmd.Id, ct);
        if (rule is null) return Result<PricingRuleResponse>.Failure(Errors.NotFound($"Pricing rule {cmd.Id}"));
        var r = rule.Activate();
        if (r.IsFailure) return Result<PricingRuleResponse>.Failure(r.Error!);
        await uow.SaveChangesAsync(ct);
        return Result<PricingRuleResponse>.Success(PricingRuleResponse.From(rule));
    }
}

public sealed class ArchivePricingRuleHandler(IPricingRuleRepository rules, IPricingUnitOfWork uow)
    : IRequestHandler<ArchivePricingRuleCommand, Result<PricingRuleResponse>>
{
    public async Task<Result<PricingRuleResponse>> Handle(ArchivePricingRuleCommand cmd, CancellationToken ct)
    {
        var rule = await rules.GetByIdAsync(cmd.Id, ct);
        if (rule is null) return Result<PricingRuleResponse>.Failure(Errors.NotFound($"Pricing rule {cmd.Id}"));
        rule.Archive();
        await uow.SaveChangesAsync(ct);
        return Result<PricingRuleResponse>.Success(PricingRuleResponse.From(rule));
    }
}

public sealed class ListPricingRulesHandler(IPricingRuleRepository rules)
    : IRequestHandler<ListPricingRulesQuery, Result<PagedResult<PricingRuleResponse>>>
{
    public async Task<Result<PagedResult<PricingRuleResponse>>> Handle(ListPricingRulesQuery q, CancellationToken ct)
    {
        var all = await rules.ListAllAsync(ct);
        var page = all.Skip((q.Pagination.NormalizedPage - 1) * q.Pagination.NormalizedPageSize)
            .Take(q.Pagination.NormalizedPageSize).Select(PricingRuleResponse.From).ToList();
        return Result<PagedResult<PricingRuleResponse>>.Success(
            new PagedResult<PricingRuleResponse>(page, q.Pagination.NormalizedPage, q.Pagination.NormalizedPageSize, all.Count));
    }
}

public sealed class QuoteBasketHandler(IPricingRuleRepository rules)
    : IRequestHandler<QuoteBasketCommand, Result<PriceQuote>>
{
    public async Task<Result<PriceQuote>> Handle(QuoteBasketCommand cmd, CancellationToken ct)
    {
        var all = await rules.ListAllAsync(ct);
        return PricingEngine.Quote(
            cmd.Lines.Select(l => new QuoteLine(l.SkuId, l.CategoryId, l.Qty, l.UnitPrice)).ToList(),
            all, cmd.CouponCodes, cmd.AsOf ?? DateTimeOffset.UtcNow);
    }
}
