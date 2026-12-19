using System.Security.Claims;
using Anaya.Pos.Application;
using Anaya.Shared.Kernel;

namespace Anaya.Pos.Api;

/// <summary>
/// Builds the POS actor from JWT claims only (Slice 3, S-E2.1/S-E2.11):
/// sub = user id, perm = permission codes, store_id = assigned stores.
/// Also stamps CreatedBy/UpdatedBy via IActorProvider. A worker scope has
/// no HttpContext, so ActorId is null there.
/// </summary>
public sealed class HttpContextActorProvider : IActorProvider
{
    private readonly IHttpContextAccessor _accessor;

    public HttpContextActorProvider(IHttpContextAccessor accessor)
    {
        _accessor = accessor;
    }

    public Guid? ActorId => CurrentActor()?.UserId;

    public PosActor? CurrentActor()
    {
        var user = _accessor.HttpContext?.User;
        return user is null ? null : FromClaims(user);
    }

    public static PosActor? FromClaims(ClaimsPrincipal user)
    {
        var sub = user.FindFirst("sub")?.Value
            ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(sub, out var id) || id == Guid.Empty)
        {
            return null;
        }

        var permissions = user.FindAll("perm").Select(c => c.Value).ToHashSet();
        var stores = user.FindAll("store_id")
            .Select(c => Guid.TryParse(c.Value, out var g) ? g : Guid.Empty)
            .Where(g => g != Guid.Empty)
            .ToHashSet();
        return new PosActor(id, permissions, stores);
    }
}
