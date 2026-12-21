using System.Security.Cryptography;
using System.Text;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Domain;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application;

/// <summary>
/// Storefront OTP + session handlers (C6 gaps G3/G4). Security rules:
/// code is 6 digits, stored only as a salted SHA-256 hash, never logged;
/// 5-minute expiry; max 5 verify attempts; 60-second resend cooldown and
/// max 5 challenges per hour per (tenant, phone); issuing supersedes any
/// live challenge. SMS delivery is a placeholder (NOT_CONFIGURED, no
/// vendor named or called): when no provider is configured and dev codes
/// are not explicitly allowed (Development + StorefrontOtp:AllowDevCode),
/// request fails 503 NOT_CONFIGURED and NO challenge row is created —
/// nothing is leaked about whether the phone is a known customer either
/// way. Refresh tokens are opaque, hash-only stored, rotated on every
/// use, 30-day expiry, reuse of a revoked token revokes the family.
/// </summary>
public static class StorefrontOtpCrypto
{
    public static string NewCode() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    public static string NewSalt() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

    public static string HashCode(string salt, Guid tenantId, string phone, string code)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{salt}:{tenantId}:{phone}:{code}"));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static bool VerifyCode(string salt, Guid tenantId, string phone,
        string code, string expectedHash)
    {
        var actual = HashCode(salt, tenantId, phone, code);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(actual), Encoding.ASCII.GetBytes(expectedHash));
    }

    public static string NewRefreshToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(64))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string HashRefreshToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))
            .ToLowerInvariant();
}

public sealed record StorefrontOtpRequestResponse(
    Guid RequestId, int ExpiresInSeconds, string DeliveryStatus, string? DevCode);

public sealed record StorefrontCustomerSummary(Guid Id, string Phone, string FullName);

public sealed record StorefrontAuthResponse(
    string AccessToken, string RefreshToken, int ExpiresInSeconds,
    StorefrontCustomerSummary Customer);

public sealed record RequestStorefrontOtpCommand(
    Guid TenantId, string Phone, bool DevCodeAllowed)
    : ICommand<StorefrontOtpRequestResponse>;

public sealed record VerifyStorefrontOtpCommand(Guid TenantId, string Phone, string Code)
    : ICommand<StorefrontAuthResponse>;

public sealed record RefreshStorefrontSessionCommand(string RefreshToken)
    : ICommand<StorefrontAuthResponse>;

public sealed record LogoutStorefrontSessionCommand(string RefreshToken) : ICommand;

public sealed class RequestStorefrontOtpCommandHandler(
    ICustomerDbContext db, StorefrontOptions options,
    CustomerIdentityOptions identity, IOverrideableTenantProvider tenant)
    : IRequestHandler<RequestStorefrontOtpCommand, Result<StorefrontOtpRequestResponse>>
{
    public const int ResendCooldownSeconds = 60;
    public const int MaxChallengesPerHour = 5;

    public async Task<Result<StorefrontOtpRequestResponse>> Handle(
        RequestStorefrontOtpCommand cmd, CancellationToken ct)
    {
        if (cmd.TenantId == Guid.Empty)
        {
            return Fail(Errors.Validation("tenantId is required."));
        }

        var normalised = PhoneNumber.Normalize(cmd.Phone,
            identity.DefaultCountryCode, identity.NationalNumberLength);
        if (normalised.IsFailure)
        {
            return Fail(normalised.Error!);
        }

        // No SMS vendor is frozen: the adapter is a NOT_CONFIGURED
        // placeholder. A configured provider name alone does not enable
        // sending (no adapter implementation exists to call).
        if (!cmd.DevCodeAllowed)
        {
            return Fail(new Error("not_configured",
                "OTP delivery is NOT_CONFIGURED: no SMS provider is frozen yet."));
        }

        if (!StorefrontCustomerToken.IsConfigured(options.SigningKey))
        {
            return Fail(new Error("not_configured",
                "StorefrontJwt:SigningKey is NOT_CONFIGURED."));
        }

        tenant.OverrideTenantId = cmd.TenantId;
        var phone = normalised.Value!;
        var now = DateTimeOffset.UtcNow;
        var recent = await db.StorefrontOtpChallenges.AsNoTracking()
            .Where(c => c.Phone == phone && c.CreatedAt > now.AddHours(-1))
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => c.CreatedAt)
            .ToListAsync(ct);
        if (recent.Count >= MaxChallengesPerHour)
        {
            return Fail(new Error("rate_limited",
                "Too many OTP requests for this number. Try again later."));
        }

        if (recent.Count > 0
            && recent[0] > now.AddSeconds(-ResendCooldownSeconds))
        {
            return Fail(new Error("rate_limited",
                "Please wait before requesting another code."));
        }

        var live = await db.StorefrontOtpChallenges
            .Where(c => c.Phone == phone && c.ConsumedAt == null)
            .ToListAsync(ct);
        foreach (var old in live)
        {
            old.Consume(now);
        }

        var code = StorefrontOtpCrypto.NewCode();
        var salt = StorefrontOtpCrypto.NewSalt();
        var challenge = StorefrontOtpChallenge.Create(phone,
            StorefrontOtpCrypto.HashCode(salt, cmd.TenantId, phone, code), salt, now);
        challenge.TenantId = cmd.TenantId;
        db.StorefrontOtpChallenges.Add(challenge);
        await db.SaveChangesAsync(ct);

        // Dev code is returned ONLY on this explicitly-allowed dev path
        // (controller gates on Development + AllowDevCode). Never logged.
        return Result<StorefrontOtpRequestResponse>.Success(
            new StorefrontOtpRequestResponse(challenge.Id,
                (int)StorefrontOtpChallenge.Lifetime.TotalSeconds, "DEV", code));
    }

    private static Result<StorefrontOtpRequestResponse> Fail(Error error) =>
        Result<StorefrontOtpRequestResponse>.Failure(error);
}

public sealed class VerifyStorefrontOtpCommandHandler(
    ICustomerDbContext db, StorefrontOptions options,
    CustomerIdentityOptions identity, IOverrideableTenantProvider tenant)
    : IRequestHandler<VerifyStorefrontOtpCommand, Result<StorefrontAuthResponse>>
{
    public async Task<Result<StorefrontAuthResponse>> Handle(
        VerifyStorefrontOtpCommand cmd, CancellationToken ct)
    {
        if (cmd.TenantId == Guid.Empty
            || string.IsNullOrWhiteSpace(cmd.Code) || cmd.Code.Trim().Length != 6
            || !cmd.Code.Trim().All(char.IsDigit))
        {
            return Fail(Errors.Unauthorized("Invalid or expired code."));
        }

        var normalised = PhoneNumber.Normalize(cmd.Phone,
            identity.DefaultCountryCode, identity.NationalNumberLength);
        if (normalised.IsFailure)
        {
            return Fail(Errors.Unauthorized("Invalid or expired code."));
        }

        if (!StorefrontCustomerToken.IsConfigured(options.SigningKey))
        {
            return Fail(new Error("not_configured",
                "StorefrontJwt:SigningKey is NOT_CONFIGURED."));
        }

        tenant.OverrideTenantId = cmd.TenantId;
        var phone = normalised.Value!;
        var now = DateTimeOffset.UtcNow;
        var challenge = await db.StorefrontOtpChallenges
            .Where(c => c.Phone == phone && c.ConsumedAt == null)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (challenge is null || !challenge.IsLive(now))
        {
            return Fail(Errors.Unauthorized("Invalid or expired code."));
        }

        if (!StorefrontOtpCrypto.VerifyCode(challenge.Salt, cmd.TenantId, phone,
                cmd.Code.Trim(), challenge.CodeHash))
        {
            challenge.RegisterFailedAttempt(now);
            await db.SaveChangesAsync(ct);
            return Fail(Errors.Unauthorized("Invalid or expired code."));
        }

        challenge.Consume(now);
        var customer = await db.Customers
            .Where(c => c.Phone == phone
                && (c.Status == Domain.Customer.Active
                    || c.Status == Domain.Customer.Inactive))
            .FirstOrDefaultAsync(ct);
        if (customer is not null && customer.Status != Domain.Customer.Active)
        {
            // Staff-deactivated account: OTP ownership does not override it.
            await db.SaveChangesAsync(ct);
            return Fail(Errors.Unauthorized("Invalid or expired code."));
        }

        if (customer is null)
        {
            var created = Domain.Customer.QuickCreate(phone, null, false, null,
                identity.DefaultCountryCode, identity.NationalNumberLength);
            if (created.IsFailure)
            {
                return Fail(created.Error!);
            }

            customer = created.Value!;
            customer.TenantId = cmd.TenantId;
            db.Customers.Add(customer);
        }

        var refreshToken = StorefrontOtpCrypto.NewRefreshToken();
        var session = StorefrontRefreshSession.Create(customer.Id, Guid.NewGuid(),
            StorefrontOtpCrypto.HashRefreshToken(refreshToken), now);
        session.TenantId = cmd.TenantId;
        db.StorefrontRefreshSessions.Add(session);
        await db.SaveChangesAsync(ct);

        return Result<StorefrontAuthResponse>.Success(BuildAuth(
            options.SigningKey!, customer, refreshToken, now));
    }

    internal static StorefrontAuthResponse BuildAuth(
        string signingKey, Domain.Customer customer, string refreshToken,
        DateTimeOffset now) =>
        new(StorefrontCustomerToken.Create(signingKey, customer.Id,
                customer.TenantId, customer.Phone ?? string.Empty, now),
            refreshToken,
            StorefrontCustomerToken.AccessTokenMinutes * 60,
            new StorefrontCustomerSummary(customer.Id,
                customer.Phone ?? string.Empty, customer.FullName));

    private static Result<StorefrontAuthResponse> Fail(Error error) =>
        Result<StorefrontAuthResponse>.Failure(error);
}

public sealed class RefreshStorefrontSessionCommandHandler(
    ICustomerDbContext db, StorefrontOptions options,
    IOverrideableTenantProvider tenant)
    : IRequestHandler<RefreshStorefrontSessionCommand, Result<StorefrontAuthResponse>>
{
    public async Task<Result<StorefrontAuthResponse>> Handle(
        RefreshStorefrontSessionCommand cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd.RefreshToken))
        {
            return Fail(Errors.Unauthorized("Invalid refresh token."));
        }

        if (!StorefrontCustomerToken.IsConfigured(options.SigningKey))
        {
            return Fail(new Error("not_configured",
                "StorefrontJwt:SigningKey is NOT_CONFIGURED."));
        }

        var hash = StorefrontOtpCrypto.HashRefreshToken(cmd.RefreshToken.Trim());
        // Tenant is unknown until the session is found: bypass the tenant
        // filter for this hash lookup only, then pin the override from the
        // session row before any further query or write.
        var session = await db.StorefrontRefreshSessions.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TokenHash == hash, ct);
        if (session is null)
        {
            return Fail(Errors.Unauthorized("Invalid refresh token."));
        }

        tenant.OverrideTenantId = session.TenantId;
        var now = DateTimeOffset.UtcNow;
        if (session.RevokedAt is not null)
        {
            // Reuse of a rotated/revoked token: revoke the whole family.
            var family = await db.StorefrontRefreshSessions
                .Where(s => s.FamilyId == session.FamilyId && s.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var member in family)
            {
                member.Revoke(now);
            }

            await db.SaveChangesAsync(ct);
            return Fail(Errors.Unauthorized("Invalid refresh token."));
        }

        if (!session.IsLive(now))
        {
            return Fail(Errors.Unauthorized("Invalid refresh token."));
        }

        var customer = await db.Customers
            .FirstOrDefaultAsync(c => c.Id == session.CustomerId
                && c.Status == Domain.Customer.Active, ct);
        if (customer is null)
        {
            return Fail(Errors.Unauthorized("Invalid refresh token."));
        }

        var refreshToken = StorefrontOtpCrypto.NewRefreshToken();
        var next = StorefrontRefreshSession.Create(customer.Id, session.FamilyId,
            StorefrontOtpCrypto.HashRefreshToken(refreshToken), now);
        next.TenantId = session.TenantId;
        db.StorefrontRefreshSessions.Add(next);
        session.Revoke(now, next.Id);
        await db.SaveChangesAsync(ct);

        return Result<StorefrontAuthResponse>.Success(
            VerifyStorefrontOtpCommandHandler.BuildAuth(
                options.SigningKey!, customer, refreshToken, now));
    }

    private static Result<StorefrontAuthResponse> Fail(Error error) =>
        Result<StorefrontAuthResponse>.Failure(error);
}

public sealed class LogoutStorefrontSessionCommandHandler(
    ICustomerDbContext db, IOverrideableTenantProvider tenant)
    : IRequestHandler<LogoutStorefrontSessionCommand, Result>
{
    public async Task<Result> Handle(
        LogoutStorefrontSessionCommand cmd, CancellationToken ct)
    {
        // Idempotent: unknown/already-revoked tokens still answer success
        // (204) so logout never leaks session existence.
        if (string.IsNullOrWhiteSpace(cmd.RefreshToken))
        {
            return Result.Success();
        }

        var hash = StorefrontOtpCrypto.HashRefreshToken(cmd.RefreshToken.Trim());
        var session = await db.StorefrontRefreshSessions.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TokenHash == hash, ct);
        if (session is null || session.RevokedAt is not null)
        {
            return Result.Success();
        }

        tenant.OverrideTenantId = session.TenantId;
        session.Revoke(DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
