using Anaya.Shared.Kernel;
namespace Anaya.Inventory.Domain;
/// <summary>Slice 8 (S-E8.12): allocation/ATP policy per tenant/channel/store.
/// ChannelPriority: lower wins scarce stock. SafetyStockQty is withheld from
/// allocation. AllowOverAllocation=false caps total allocated at ATP−safety.</summary>
public sealed class AllocationPolicy : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Channel { get; private set; } = string.Empty;
    public Guid? StoreId { get; private set; }
    public int ChannelPriority { get; private set; }
    public decimal SafetyStockQty { get; private set; }
    public bool AllowOverAllocation { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private AllocationPolicy() { }
    public static Result<AllocationPolicy> Create(string channel, Guid? storeId,
        int channelPriority, decimal safetyStockQty, bool allowOverAllocation)
    {
        if (string.IsNullOrWhiteSpace(channel))
            return Result<AllocationPolicy>.Failure(Errors.Validation("Channel is required."));
        if (channelPriority < 1)
            return Result<AllocationPolicy>.Failure(Errors.Validation("ChannelPriority must be at least 1."));
        if (safetyStockQty < 0)
            return Result<AllocationPolicy>.Failure(Errors.Validation("SafetyStockQty must not be negative."));
        return Result<AllocationPolicy>.Success(new AllocationPolicy
        {
            Id = Guid.NewGuid(), Channel = channel.Trim().ToUpperInvariant(), StoreId = storeId,
            ChannelPriority = channelPriority, SafetyStockQty = safetyStockQty,
            AllowOverAllocation = allowOverAllocation,
        });
    }
}
/// <summary>Deterministic scarce-stock split (S-E8.12): demands served in
/// channel-priority order (ties: input order), safety stock withheld unless
/// over-allocation is allowed for that channel.</summary>
public static class AllocationPolicyEngine
{
    public sealed record Demand(string Channel, decimal Qty);
    public sealed record Grant(string Channel, decimal RequestedQty, decimal GrantedQty, decimal ShortQty);
    public static IReadOnlyList<Grant> Evaluate(decimal atp,
        IReadOnlyList<AllocationPolicy> policies, IReadOnlyList<Demand> demands)
    {
        var byChannel = policies.GroupBy(p => p.Channel).ToDictionary(g => g.Key, g => g.First());
        var ordered = demands.Select((d, i) => (d, i))
            .OrderBy(x => byChannel.TryGetValue(x.d.Channel.ToUpperInvariant(), out var p) ? p.ChannelPriority : int.MaxValue)
            .ThenBy(x => x.i).ToList();
        var remaining = Math.Max(0, atp);
        var grants = new List<Grant>();
        foreach (var (d, _) in ordered)
        {
            byChannel.TryGetValue(d.Channel.ToUpperInvariant(), out var policy);
            var floor = policy is { AllowOverAllocation: false } ? policy.SafetyStockQty : 0m;
            var grantable = Math.Max(0, remaining - floor);
            var granted = Math.Min(Math.Max(0, d.Qty), grantable);
            remaining -= granted;
            grants.Add(new Grant(d.Channel, d.Qty, granted, Math.Max(0, d.Qty) - granted));
        }
        return grants;
    }
}
