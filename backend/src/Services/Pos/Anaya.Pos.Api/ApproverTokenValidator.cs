using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Anaya.Pos.Application;
using Anaya.Shared.Kernel;
using Microsoft.IdentityModel.Tokens;

namespace Anaya.Pos.Api;

/// <summary>
/// Manager step-up (Slice 3, S-E2.1/S-E2.2): the approver authenticates with
/// their OWN access token, presented in the X-Approver-Authorization header
/// (Bearer ...). It is validated exactly like a primary token — signature,
/// issuer, audience, lifetime — and must belong to the same tenant as the
/// actor. The approver is therefore a proven identity holding real perm
/// claims, never a GUID typed into a request body. No passwords are stored
/// or checked here; Identity/Keycloak remains the credential owner.
/// </summary>
public sealed class ApproverTokenValidator
{
    public const string HeaderName = "X-Approver-Authorization";

    private readonly TokenValidationParameters _parameters;

    public ApproverTokenValidator(IConfiguration config)
    {
        _parameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(config["Jwt:SigningKey"]!)),
            ValidateIssuer = true,
            ValidIssuer = config["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = config["Jwt:Audience"],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "sub",
        };
    }

    /// <summary>Null when no approver header was presented (the handler then
    /// decides whether an approver was required); failure when a header was
    /// presented but does not validate.</summary>
    public Result<PosActor?> Validate(HttpRequest request, Guid actorTenantId)
    {
        var header = request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(header))
        {
            return Result<PosActor?>.Success(null);
        }

        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? header["Bearer ".Length..].Trim()
            : header.Trim();
        try
        {
            var principal = new JwtSecurityTokenHandler()
                .ValidateToken(token, _parameters, out _);
            var tenantClaim = principal.FindFirst("tenant_id")?.Value;
            if (!Guid.TryParse(tenantClaim, out var tenantId) || tenantId != actorTenantId)
            {
                return Result<PosActor?>.Failure(Errors.Unauthorized(
                    "The approver token belongs to a different tenant."));
            }

            var approver = HttpContextActorProvider.FromClaims(principal);
            return approver is null
                ? Result<PosActor?>.Failure(Errors.Unauthorized(
                    "The approver token has no usable user id."))
                : Result<PosActor?>.Success(approver);
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            return Result<PosActor?>.Failure(Errors.Unauthorized(
                "The approver token is invalid or expired. The manager must sign in again."));
        }
    }
}
