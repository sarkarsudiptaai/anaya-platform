using Microsoft.AspNetCore.Authorization;

namespace Anaya.Shared.Security;

/// <summary>
/// Succeeds iff the authenticated user has a "perm" claim equal to the required code.
/// No service call, no database lookup: the JWT is validated locally and the claims
/// in the token are the whole basis for the decision.
/// </summary>
public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.User.HasClaim("perm", requirement.Code)
            // Slice 3 (S-E2.2): legacy pos.write implies only non-sensitive
            // till actions. It never implies void/close/resolve/approve.
            || (context.User.HasClaim("perm", "pos.write")
                && requirement.Code is "pos.sell" or "pos.day.open" or "pos.sync.write")
            // Slice 9: legacy orders.write implies billing/delivery writes,
            // never settlement approval (maker-checker stays granular).
            || (context.User.HasClaim("perm", "orders.write")
                && requirement.Code is "orders.billing.write" or "orders.delivery.write"))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
