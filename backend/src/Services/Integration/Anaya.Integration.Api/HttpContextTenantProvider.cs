using Anaya.Shared.Kernel;

namespace Anaya.Integration.Api;

/// <summary>
/// Tenant for the current request: the tenant_id claim from the JWT when the
/// caller is authenticated, else the configured Tenancy:DefaultTenantId (dev
/// default 00000000-0000-0000-0000-000000000001). Registered scoped — one
/// instance per request, so the tenant can never leak across requests.
///
/// A background worker scope has no HTTP request, so the claim/default path
/// would silently stamp the default tenant on everything that worker writes
/// (outbox rows included). Workers therefore set <see cref="OverrideTenantId"/>
/// from the event's tenant before resolving a handler; the override lives
/// only in that scope and can never leak across messages.
/// </summary>
public sealed class HttpContextTenantProvider : IOverrideableTenantProvider
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly Guid _defaultTenantId;

    public HttpContextTenantProvider(IHttpContextAccessor httpContextAccessor, IConfiguration config)
    {
        _httpContextAccessor = httpContextAccessor;
        _defaultTenantId = Guid.TryParse(config["Tenancy:DefaultTenantId"], out var configured)
            ? configured
            : Guid.Parse("00000000-0000-0000-0000-000000000001");
    }

    /// <summary>
    /// Set by a background worker from the event it is handling. When set,
    /// it wins over the JWT claim and the configured default.
    /// </summary>
    public Guid? OverrideTenantId { get; set; }

    public Guid TenantId
    {
        get
        {
            if (OverrideTenantId.HasValue && OverrideTenantId.Value != Guid.Empty)
            {
                return OverrideTenantId.Value;
            }

            var claim = _httpContextAccessor.HttpContext?.User.FindFirst("tenant_id")?.Value;
            if (claim is not null && Guid.TryParse(claim, out var tenantId) && tenantId != Guid.Empty)
            {
                return tenantId;
            }

            return _defaultTenantId;
        }
    }
}
