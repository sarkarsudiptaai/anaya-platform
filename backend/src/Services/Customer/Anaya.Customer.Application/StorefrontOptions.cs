namespace Anaya.Customer.Application;

/// <summary>
/// Storefront auth configuration (C6/G3/G4), bound in Infrastructure DI
/// from <c>StorefrontJwt:SigningKey</c>, <c>StorefrontOtp:AllowDevCode</c>
/// and <c>StorefrontOtp:SmsProvider</c>. Defaults are fail-closed: no key
/// (customer-token endpoints answer 503 NOT_CONFIGURED, the rest of the
/// service is unaffected), no dev code, no SMS provider (placeholder —
/// no vendor is named or called until Babi freezes one).
/// </summary>
public sealed class StorefrontOptions
{
    public string? SigningKey { get; set; }
    public bool AllowDevCode { get; set; }
    public string? SmsProvider { get; set; }
}
