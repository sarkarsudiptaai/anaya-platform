using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Planning.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
namespace Anaya.Planning.Application.Commands.Replenishment;

/// <summary>S-E8.4: upsert parameter per SKU×store (config; import = repeated upsert).</summary>
public sealed record UpsertReplenishmentParameterCommand(UpsertReplenishmentParameterRequest Request)
    : ICommand<ReplenishmentParameterResponse>;
public sealed class UpsertReplenishmentParameterCommandValidator
    : AbstractValidator<UpsertReplenishmentParameterCommand>
{
    public UpsertReplenishmentParameterCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.MaxQty).GreaterThan(0);
    }
}
public sealed class UpsertReplenishmentParameterCommandHandler
    : IRequestHandler<UpsertReplenishmentParameterCommand, Result<ReplenishmentParameterResponse>>
{
    private readonly IReplenishmentParameterRepository _params;
    private readonly IUnitOfWork _uow;
    public UpsertReplenishmentParameterCommandHandler(IReplenishmentParameterRepository p, IUnitOfWork uow)
    { _params = p; _uow = uow; }
    public async Task<Result<ReplenishmentParameterResponse>> Handle(
        UpsertReplenishmentParameterCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var existing = (await _params.ListAsync(
            x => x.SkuId == r.SkuId && x.StoreId == r.StoreId, new PaginationParams(1, 1), ct))
            .Items.FirstOrDefault();
        if (existing is null)
        {
            var created = ReplenishmentParameter.Create(r.SkuId, r.StoreId, r.ReorderPointQty,
                r.MinQty, r.MaxQty, r.SafetyStockQty, r.LeadTimeDays, r.PresentationQty,
                r.SourceKind, r.SupplierId, r.FromStoreId);
            if (created.IsFailure) return Result<ReplenishmentParameterResponse>.Failure(created.Error!);
            _params.Add(created.Value!);
            await _uow.SaveChangesAsync(ct);
            return Result<ReplenishmentParameterResponse>.Success(
                ReplenishmentParameterResponse.From(created.Value!));
        }
        var updated = existing.Update(r.ReorderPointQty, r.MinQty, r.MaxQty, r.SafetyStockQty,
            r.LeadTimeDays, r.PresentationQty, r.SourceKind, r.SupplierId, r.FromStoreId, r.IsActive);
        if (updated.IsFailure) return Result<ReplenishmentParameterResponse>.Failure(updated.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<ReplenishmentParameterResponse>.Success(
            ReplenishmentParameterResponse.From(existing));
    }
}
public sealed record ListReplenishmentParametersQuery(Guid? StoreId)
    : IQuery<IReadOnlyList<ReplenishmentParameterResponse>>;
public sealed class ListReplenishmentParametersQueryHandler
    : IRequestHandler<ListReplenishmentParametersQuery, Result<IReadOnlyList<ReplenishmentParameterResponse>>>
{
    private readonly IReplenishmentParameterRepository _params;
    public ListReplenishmentParametersQueryHandler(IReplenishmentParameterRepository p) => _params = p;
    public async Task<Result<IReadOnlyList<ReplenishmentParameterResponse>>> Handle(
        ListReplenishmentParametersQuery q, CancellationToken ct)
    {
        var all = new List<ReplenishmentParameter>(); var page = 1;
        while (true)
        {
            var r = await _params.ListAsync(
                x => q.StoreId == null || x.StoreId == q.StoreId, new PaginationParams(page, 100), ct);
            all.AddRange(r.Items);
            if (all.Count >= r.Total || r.Items.Count == 0) break;
            page++;
        }
        return Result<IReadOnlyList<ReplenishmentParameterResponse>>.Success(
            all.Select(ReplenishmentParameterResponse.From).ToList());
    }
}

/// <summary>S-E8.5: evaluate signal from a caller-supplied ATP/in-transit
/// snapshot; triggered + no pending suggestion → creates PENDING suggestion
/// (human approval retained; approval emits ReplenishmentApproved with
/// linkage for draft PO/transfer creation downstream).</summary>
public sealed record EvaluateReplenishmentSignalCommand(EvaluateReplenishmentSignalRequest Request)
    : ICommand<EvaluateReplenishmentSignalResponse>;
public sealed class EvaluateReplenishmentSignalCommandValidator
    : AbstractValidator<EvaluateReplenishmentSignalCommand>
{
    public EvaluateReplenishmentSignalCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.InTransitQty).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.AvgDailyDemand).GreaterThanOrEqualTo(0);
    }
}
public sealed class EvaluateReplenishmentSignalCommandHandler
    : IRequestHandler<EvaluateReplenishmentSignalCommand, Result<EvaluateReplenishmentSignalResponse>>
{
    private readonly IReplenishmentParameterRepository _params;
    private readonly IReplenishmentSuggestionRepository _suggestions;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    public EvaluateReplenishmentSignalCommandHandler(IReplenishmentParameterRepository p,
        IReplenishmentSuggestionRepository s, IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    { _params = p; _suggestions = s; _uow = uow; _outbox = outbox; _tenant = tenant; }
    public async Task<Result<EvaluateReplenishmentSignalResponse>> Handle(
        EvaluateReplenishmentSignalCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var param = (await _params.ListAsync(
            x => x.SkuId == r.SkuId && x.StoreId == r.StoreId, new PaginationParams(1, 1), ct))
            .Items.FirstOrDefault();
        if (param is null)
            return Result<EvaluateReplenishmentSignalResponse>.Failure(Errors.Validation(
                "No replenishment parameter for this SKU/store; configure one first (S-E8.4)."));
        var signal = ReplenishmentSignalEngine.Evaluate(param, r.AtpQty, r.InTransitQty, r.AvgDailyDemand);
        if (!signal.Triggered)
            return Result<EvaluateReplenishmentSignalResponse>.Success(new(
                false, signal.ProjectedQty, signal.TriggerQty, 0, signal.Reason, null, false));
        var pending = (await _suggestions.ListAsync(
            x => x.SkuId == r.SkuId && x.StoreId == r.StoreId
                 && x.Status == ReplenishmentSuggestion.Pending,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        if (pending is not null)
            return Result<EvaluateReplenishmentSignalResponse>.Success(new(
                true, signal.ProjectedQty, signal.TriggerQty, signal.SuggestedQty, signal.Reason,
                ReplenishmentSuggestionResponse.From(pending), true));
        var created = ReplenishmentSuggestion.Create(r.SkuId, r.StoreId, signal.SuggestedQty, signal.Reason);
        if (created.IsFailure) return Result<EvaluateReplenishmentSignalResponse>.Failure(created.Error!);
        created.Value!.SetLinkage(param.SourceKind, param.SupplierId, param.FromStoreId,
            param.Id, r.AtpQty, r.InTransitQty);
        _suggestions.Add(created.Value);
        await _outbox.AddAsync("ReplenishmentSuggestion", created.Value.Id,
            nameof(ReplenishmentSuggested),
            new ReplenishmentSuggested(_tenant.TenantId, created.Value.Id, r.SkuId, r.StoreId,
                signal.SuggestedQty, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<EvaluateReplenishmentSignalResponse>.Success(new(
            true, signal.ProjectedQty, signal.TriggerQty, signal.SuggestedQty, signal.Reason,
            ReplenishmentSuggestionResponse.From(created.Value), false));
    }
}
