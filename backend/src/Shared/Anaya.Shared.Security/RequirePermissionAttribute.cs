using Microsoft.AspNetCore.Authorization;

namespace Anaya.Shared.Security;

/// <summary>
/// Authorize by permission code: [RequirePermission("identity.users.manage")].
/// The policy name "perm:&lt;code&gt;" is resolved on demand by
/// <see cref="PermissionPolicyProvider"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute : AuthorizeAttribute
{
    public RequirePermissionAttribute(string code)
    {
        Policy = $"perm:{code}";
    }
}
