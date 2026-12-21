using System.Text;
using Anaya.Customer.Application;
using Anaya.Customer.Domain;
using Anaya.Shared.Security;
using FluentAssertions;
using Xunit;

namespace Anaya.Customer.Tests;

/// <summary>
/// C6/G3-G5 storefront auth unit tests: OTP hash-only storage semantics,
/// attempt/expiry rules, customer JWT audience/claims, and staff-token
/// rejection. No database needed.
/// </summary>
public sealed class StorefrontAuthTests
{
    private const string Key = "test-storefront-signing-key-at-least-32-chars!!";
    private const string StaffKey = "dev-only-signing-key-do-not-use-in-production-000000";

    [Fact]
    public void OtpCode_IsSixDigits_AndHashVerifiesOnlyForSameTenantPhoneCode()
    {
        var code = StorefrontOtpCrypto.NewCode();
        code.Should().HaveLength(6).And.MatchRegex("^[0-9]{6}$");

        var tenant = Guid.NewGuid();
        var salt = StorefrontOtpCrypto.NewSalt();
        var hash = StorefrontOtpCrypto.HashCode(salt, tenant, "9876543210", "123456");
        hash.Should().NotContain("123456");
        StorefrontOtpCrypto.VerifyCode(salt, tenant, "9876543210", "123456", hash)
            .Should().BeTrue();
        StorefrontOtpCrypto.VerifyCode(salt, tenant, "9876543210", "654321", hash)
            .Should().BeFalse();
        StorefrontOtpCrypto.VerifyCode(salt, Guid.NewGuid(), "9876543210", "123456", hash)
            .Should().BeFalse();
        StorefrontOtpCrypto.VerifyCode(salt, tenant, "9876543211", "123456", hash)
            .Should().BeFalse();
    }

    [Fact]
    public void OtpChallenge_ExpiresInFiveMinutes_AndLocksAfterFiveAttempts()
    {
        var now = DateTimeOffset.UtcNow;
        var challenge = StorefrontOtpChallenge.Create("9876543210", "hash", "salt", now);
        challenge.IsLive(now.AddMinutes(4)).Should().BeTrue();
        challenge.IsLive(now.AddMinutes(6)).Should().BeFalse();

        for (var i = 0; i < StorefrontOtpChallenge.MaxAttempts - 1; i++)
        {
            challenge.RegisterFailedAttempt(now).Should().BeFalse();
        }

        challenge.RegisterFailedAttempt(now).Should().BeTrue();
        challenge.IsLive(now).Should().BeFalse();
    }

    [Fact]
    public void CustomerToken_ValidatesWithCustomerClaims()
    {
        var customerId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var token = StorefrontCustomerToken.Create(Key, customerId, tenantId, "9876543210", now);

        StorefrontCustomerToken.TryValidate(token, Key, now, out var principal)
            .Should().BeTrue();
        principal!.CustomerId.Should().Be(customerId);
        principal.TenantId.Should().Be(tenantId);
        principal.Phone.Should().Be("9876543210");

        // Expired (15 min + skew) is rejected.
        StorefrontCustomerToken.TryValidate(token, Key, now.AddMinutes(20), out _)
            .Should().BeFalse();
        // Wrong key is rejected.
        StorefrontCustomerToken.TryValidate(token, StaffKey, now, out _).Should().BeFalse();
    }

    [Fact]
    public void StaffShapedToken_IsRejectedAsCustomerToken()
    {
        // A token with staff issuer/audience and no token_type=customer,
        // even signed with the storefront key, must not validate.
        var now = DateTimeOffset.UtcNow;
        var header = Base64Url("""{"alg":"HS256","typ":"JWT"}""");
        var payload = Base64Url(
            $$"""{"iss":"anaya-identity","aud":"anaya-services","sub":"{{Guid.NewGuid()}}","tenant_id":"{{Guid.NewGuid()}}","exp":{{now.AddMinutes(15).ToUnixTimeSeconds()}}}""");
        var input = $"{header}.{payload}";
        using var hmac = new System.Security.Cryptography.HMACSHA256(
            Encoding.UTF8.GetBytes(Key));
        var signature = Base64Url(hmac.ComputeHash(Encoding.ASCII.GetBytes(input)));
        StorefrontCustomerToken.TryValidate($"{input}.{signature}", Key, now, out _)
            .Should().BeFalse();
    }

    [Fact]
    public void RefreshToken_HashIsStableAndNotTheToken()
    {
        var token = StorefrontOtpCrypto.NewRefreshToken();
        var hash = StorefrontOtpCrypto.HashRefreshToken(token);
        hash.Should().NotBe(token);
        StorefrontOtpCrypto.HashRefreshToken(token).Should().Be(hash);
        StorefrontOtpCrypto.HashRefreshToken(token + "x").Should().NotBe(hash);
    }

    private static string Base64Url(string text) => Base64Url(Encoding.UTF8.GetBytes(text));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
