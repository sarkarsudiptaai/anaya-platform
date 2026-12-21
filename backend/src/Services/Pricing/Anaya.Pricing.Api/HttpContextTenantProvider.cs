using Anaya.Shared.Kernel;

namespace Anaya.Pricing.Api;

/// <summary>
/// Tenant for the current request: the tenant_id claim from the JWT when the
/// caller is authenticated, else the configured Tenancy:DefaultTenantId (dev
/// default 00000000-0000-0000-0000-000000000001). Registered scoped — one
/// instance per request, so the tenant can never leak across requests.
/// Same as Identity's HttpContextTenantProvider.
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
    /// Set explicitly by storefront (C6/G2) public reads from the validated
    /// tenantId query parameter — never from staff claims. When set, it wins
    /// over the JWT claim and the configured default. Scoped per request.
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
