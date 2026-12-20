using System.Security.Claims;
using Anaya.Shared.Kernel;

namespace Anaya.Orders.Api;

/// <summary>
/// Actor from JWT claims only (Slice 9): sub = user id. Approver/creator
/// identity for POD, COD, settlement and cancel-after-pick comes from
/// here, never from a request body. Worker scopes have no HttpContext.
/// </summary>
public sealed class HttpContextActorProvider : IActorProvider
{
    private readonly IHttpContextAccessor _accessor;
    public HttpContextActorProvider(IHttpContextAccessor accessor) => _accessor = accessor;

    public Guid? ActorId
    {
        get
        {
            var user = _accessor.HttpContext?.User;
            var sub = user?.FindFirst("sub")?.Value
                ?? user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            return Guid.TryParse(sub, out var id) && id != Guid.Empty ? id : null;
        }
    }
}
