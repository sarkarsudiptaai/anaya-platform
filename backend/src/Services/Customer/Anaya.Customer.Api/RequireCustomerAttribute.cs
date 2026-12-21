using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Anaya.Customer.Api;

/// <summary>
/// Storefront customer auth filter (C6/G5): validates ONLY a customer JWT
/// (issuer anaya-customer, audience anaya-storefront, token_type=customer,
/// StorefrontJwt:SigningKey). A staff JWT is rejected here even though it
/// is a valid platform token. On success the principal is stashed in
/// HttpContext.Items and the tenant override is pinned from the token's
/// tenant_id claim — query/body tenant values are never trusted on
/// authenticated storefront routes. Controllers using this filter are
/// [AllowAnonymous] w.r.t. the staff fallback policy; this filter is the
/// gate. Missing signing key answers 503 NOT_CONFIGURED. (Orders carries
/// the same small filter over the shared validator.)
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireCustomerAttribute : Attribute, IAsyncAuthorizationFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        var signingKey = config["StorefrontJwt:SigningKey"];
        if (!StorefrontCustomerToken.IsConfigured(signingKey))
        {
            context.Result = Problem(503, "NOT_CONFIGURED",
                "Storefront customer auth is NOT_CONFIGURED.");
            return Task.CompletedTask;
        }

        var header = http.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? header["Bearer ".Length..].Trim()
            : null;
        if (!StorefrontCustomerToken.TryValidate(
                token, signingKey, DateTimeOffset.UtcNow, out var principal)
            || principal is null)
        {
            context.Result = Problem(401, "unauthorized",
                "A valid customer token is required.");
            return Task.CompletedTask;
        }

        http.Items[StorefrontCustomerToken.ItemsKey] = principal;
        http.RequestServices.GetRequiredService<IOverrideableTenantProvider>()
            .OverrideTenantId = principal.TenantId;
        return Task.CompletedTask;
    }

    private static ObjectResult Problem(int status, string code, string detail) =>
        new(new ProblemDetails
        {
            Status = status,
            Title = detail,
            Detail = detail,
            Extensions = { ["code"] = code },
        })
        { StatusCode = status };
}
