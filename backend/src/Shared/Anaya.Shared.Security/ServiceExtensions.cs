using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Shared.Security;

/// <summary>
/// Registers the permission policy provider and handler. Every service Api calls
/// this once, alongside its JWT bearer setup, and then uses
/// <see cref="RequirePermissionAttribute"/> on its controllers.
/// </summary>
public static class ServiceExtensions
{
    public static IServiceCollection AddPermissionAuthorization(this IServiceCollection services)
    {
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        return services;
    }
}
