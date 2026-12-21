using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Anaya.Shared.Security;

/// <summary>
/// Storefront customer JWT (C6 gaps G4/G5, Babi approved additive backend
/// 2026-12-21). A SEPARATE trust zone from staff tokens: issuer
/// <c>anaya-customer</c>, audience <c>anaya-storefront</c>, claim
/// <c>token_type=customer</c>, HS256 with its own signing key
/// (<c>StorefrontJwt:SigningKey</c>). A staff JWT (issuer anaya-identity,
/// audience anaya-services, no token_type=customer, different key) can
/// never validate here, and a customer JWT can never validate as staff.
///
/// Implemented dependency-free (HMAC-SHA256 + base64url + JSON) so
/// Shared.Security needs no new package; alg is pinned to HS256, the
/// signature is compared in constant time, exp/nbf are enforced with a
/// 30-second clock skew (same skew as the staff JwtBearer setup).
/// </summary>
public sealed record StorefrontCustomerPrincipal(Guid CustomerId, Guid TenantId, string Phone);

public static class StorefrontCustomerToken
{
    public const string Issuer = "anaya-customer";
    public const string Audience = "anaya-storefront";
    public const string TokenType = "customer";
    public const int AccessTokenMinutes = 15;
    public const int MinSigningKeyLength = 32;

    /// <summary>HttpContext.Items key the RequireCustomer filters stash the principal under.</summary>
    public const string ItemsKey = "StorefrontCustomer";

    public static bool IsConfigured(string? signingKey) =>
        !string.IsNullOrWhiteSpace(signingKey) && signingKey.Length >= MinSigningKeyLength;

    public static string Create(string signingKey, Guid customerId, Guid tenantId,
        string phone, DateTimeOffset now)
    {
        var header = Base64UrlEncode(Encoding.UTF8.GetBytes(
            """{"alg":"HS256","typ":"JWT"}"""));
        var payloadJson = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["iss"] = Issuer,
            ["aud"] = Audience,
            ["sub"] = customerId.ToString(),
            ["customer_id"] = customerId.ToString(),
            ["tenant_id"] = tenantId.ToString(),
            ["phone"] = phone,
            ["token_type"] = TokenType,
            ["jti"] = Guid.NewGuid().ToString(),
            ["iat"] = now.ToUnixTimeSeconds(),
            ["nbf"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(AccessTokenMinutes).ToUnixTimeSeconds(),
        });
        var payload = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        var signingInput = $"{header}.{payload}";
        return $"{signingInput}.{Sign(signingKey, signingInput)}";
    }

    public static bool TryValidate(string? token, string? signingKey, DateTimeOffset now,
        out StorefrontCustomerPrincipal? principal)
    {
        principal = null;
        if (!IsConfigured(signingKey) || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var parts = token.Trim().Split('.');
        if (parts.Length != 3)
        {
            return false;
        }

        try
        {
            using var headerDoc = JsonDocument.Parse(Base64UrlDecode(parts[0]));
            if (!headerDoc.RootElement.TryGetProperty("alg", out var alg)
                || alg.GetString() != "HS256")
            {
                return false;
            }

            var expected = Sign(signingKey!, $"{parts[0]}.{parts[1]}");
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(expected),
                    Encoding.ASCII.GetBytes(parts[2])))
            {
                return false;
            }

            using var payloadDoc = JsonDocument.Parse(Base64UrlDecode(parts[1]));
            var p = payloadDoc.RootElement;
            if (GetString(p, "iss") != Issuer
                || GetString(p, "aud") != Audience
                || GetString(p, "token_type") != TokenType)
            {
                return false;
            }

            var nowSeconds = now.ToUnixTimeSeconds();
            if (!p.TryGetProperty("exp", out var exp) || !exp.TryGetInt64(out var expSeconds)
                || nowSeconds > expSeconds + 30)
            {
                return false;
            }

            if (p.TryGetProperty("nbf", out var nbf) && nbf.TryGetInt64(out var nbfSeconds)
                && nowSeconds + 30 < nbfSeconds)
            {
                return false;
            }

            if (!Guid.TryParse(GetString(p, "customer_id"), out var customerId)
                || customerId == Guid.Empty
                || !Guid.TryParse(GetString(p, "sub"), out var sub)
                || sub != customerId
                || !Guid.TryParse(GetString(p, "tenant_id"), out var tenantId)
                || tenantId == Guid.Empty)
            {
                return false;
            }

            principal = new StorefrontCustomerPrincipal(
                customerId, tenantId, GetString(p, "phone") ?? string.Empty);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or JsonException
                                       or ArgumentException)
        {
            return false;
        }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string Sign(string signingKey, string signingInput)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(signingKey));
        return Base64UrlEncode(hmac.ComputeHash(Encoding.ASCII.GetBytes(signingInput)));
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
        return Convert.FromBase64String(padded);
    }
}
