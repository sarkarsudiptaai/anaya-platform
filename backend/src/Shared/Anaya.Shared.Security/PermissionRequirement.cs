using Microsoft.AspNetCore.Authorization;

namespace Anaya.Shared.Security;

/// <summary>
/// One permission check: the caller must hold the permission code as a "perm" claim
/// in its access token. Services check permissions, never role names — roles are
/// just named bundles of permissions, managed by the Identity service.
/// </summary>
public sealed class PermissionRequirement : IAuthorizationRequirement
{
    public PermissionRequirement(string code)
    {
        Code = code;
    }

    public string Code { get; }
}
