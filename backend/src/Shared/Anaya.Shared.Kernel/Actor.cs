namespace Anaya.Shared.Kernel;

/// <summary>
/// The authenticated actor for the current request, resolved from JWT claims
/// by the Api layer — never from a request body (Slice 3, S-E2.1). The
/// DbContext stamps CreatedBy/UpdatedBy from this; background workers have
/// no actor (null) and their writes stay unattributed rather than forged.
/// </summary>
public interface IActorProvider
{
    Guid? ActorId { get; }
}

/// <summary>Fixed actor for tests and local single-user runs.</summary>
public sealed class FixedActorProvider(Guid? actorId) : IActorProvider
{
    public Guid? ActorId => actorId;
}
