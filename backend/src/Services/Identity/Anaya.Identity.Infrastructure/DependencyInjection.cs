using Anaya.Identity.Application;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Application.Services;
using Anaya.Identity.Infrastructure.Auth;
using Anaya.Identity.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Anaya.Identity.Infrastructure;

/// <summary>
/// Infrastructure registrations. The DbContext itself is registered in the Api
/// (AddDbContext), and the OutboxRelayWorker is registered there as a hosted
/// service — both mirror how Catalog's Program.cs wires them.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddIdentityInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Fail fast at startup: a missing or too-short JWT signing key must stop
        // the service while it is still wiring up, not at the first login.
        JwtTokenService.ValidateSigningKey(config["Jwt:SigningKey"]);

        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IUserIdentityRepository, UserIdentityRepository>();
        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        // Typed HttpClient for the OIDC provider (IHttpClientFactory).
        services.AddHttpClient<IExternalAuthProvider, OidcAuthProvider>();
        services.AddScoped<IOutboxWriter, OutboxWriter>();
        // Invite delivery: NOT_CONFIGURED placeholder until an email /
        // Keycloak-admin provider is frozen (no vendor invented).
        services.AddScoped<IInviteDeliveryAdapter, NotConfiguredInviteDeliveryAdapter>();
        return services;
    }
}
