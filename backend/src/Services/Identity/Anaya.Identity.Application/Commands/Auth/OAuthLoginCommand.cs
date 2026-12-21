using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Application.Services;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Auth;

/// <summary>
/// Signs a user in through an external OAuth provider — no passwords anywhere.
/// Exactly one path: an authorization code (+ redirect URI) exchanged at the
/// provider, or a provider ID token validated directly. The provider proves
/// who the user is; this service only decides what they may do and mints the
/// platform tokens. Unknown identity and inactive users return the same generic
/// Unauthorized. No outbox event — token issuance is internal.
/// </summary>
public sealed record OAuthLoginCommand(
    string? AuthorizationCode,
    string? RedirectUri,
    string? IdToken) : ICommand<AuthResponse>;

public sealed class OAuthLoginCommandValidator : AbstractValidator<OAuthLoginCommand>
{
    public OAuthLoginCommandValidator()
    {
        RuleFor(x => x).Must(HasExactlyOnePath)
            .WithMessage("Provide either an authorization code with a redirect URI, or an ID token.");
        RuleFor(x => x.AuthorizationCode).NotEmpty().MaximumLength(2048)
            .When(x => string.IsNullOrWhiteSpace(x.IdToken));
        RuleFor(x => x.RedirectUri).NotEmpty().MaximumLength(2048)
            .When(x => string.IsNullOrWhiteSpace(x.IdToken));
        RuleFor(x => x.RedirectUri)
            .Must(uri => Uri.TryCreate(uri, UriKind.Absolute, out var parsed)
                && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps))
            .WithMessage("RedirectUri must be an absolute http(s) URI.")
            .When(x => string.IsNullOrWhiteSpace(x.IdToken) && !string.IsNullOrWhiteSpace(x.RedirectUri));
        RuleFor(x => x.IdToken).MaximumLength(8192)
            .When(x => x.IdToken is not null);
    }

    private static bool HasExactlyOnePath(OAuthLoginCommand cmd)
    {
        var byCode = !string.IsNullOrWhiteSpace(cmd.AuthorizationCode);
        var byToken = !string.IsNullOrWhiteSpace(cmd.IdToken);
        return byCode != byToken;
    }
}

public sealed class OAuthLoginCommandHandler : IRequestHandler<OAuthLoginCommand, Result<AuthResponse>>
{
    private readonly IExternalAuthProvider _auth;
    private readonly IUserIdentityRepository _identities;
    private readonly IUserRepository _users;
    private readonly IRoleRepository _roles;
    private readonly IRefreshTokenRepository _refreshTokens;
    private readonly IUnitOfWork _uow;
    private readonly IJwtTokenService _tokens;

    public OAuthLoginCommandHandler(
        IExternalAuthProvider auth,
        IUserIdentityRepository identities,
        IUserRepository users,
        IRoleRepository roles,
        IRefreshTokenRepository refreshTokens,
        IUnitOfWork uow,
        IJwtTokenService tokens)
    {
        _auth = auth;
        _identities = identities;
        _users = users;
        _roles = roles;
        _refreshTokens = refreshTokens;
        _uow = uow;
        _tokens = tokens;
    }

    public async Task<Result<AuthResponse>> Handle(OAuthLoginCommand cmd, CancellationToken ct)
    {
        // Resolve the external identity. The provider returns the same generic
        // Unauthorized for a bad code and an invalid token — the caller cannot
        // tell which one failed.
        Result<ExternalIdentity> identityResult = !string.IsNullOrWhiteSpace(cmd.IdToken)
            ? await _auth.ValidateIdTokenAsync(cmd.IdToken, ct)
            : await _auth.ExchangeCodeAsync(cmd.AuthorizationCode!, cmd.RedirectUri!, ct);
        if (identityResult.IsFailure)
        {
            return Result<AuthResponse>.Failure(identityResult.Error!);
        }

        var external = identityResult.Value!;
        User? user;
        var link = await _identities.GetByProviderSubjectAsync(external.Provider, external.Subject, ct);
        if (link is not null)
        {
            user = await _users.GetByIdUnfilteredAsync(link.UserId, ct);
            if (user is null)
            {
                // A link pointing at no user is inconsistent data — do not try to
                // repair it in the login path.
                return Result<AuthResponse>.Failure(Errors.Unauthorized("Invalid identity."));
            }
        }
        else
        {
            // No linked identity: match by email (JIT linking). No user at all
            // means no account — the administrator must create one first; there
            // is no auto-provisioning in v1.
            user = await _users.GetByEmailAsync(external.Email, ct);
            if (user is null)
            {
                return Result<AuthResponse>.Failure(
                    Errors.Unauthorized("No account for this email — ask your administrator."));
            }
        }

        if (user.Status != User.Active)
        {
            return Result<AuthResponse>.Failure(Errors.Unauthorized("Invalid identity."));
        }

        if (link is null)
        {
            var linkResult = UserIdentity.Create(user.TenantId, user.Id, external.Provider, external.Subject);
            if (linkResult.IsFailure)
            {
                return Result<AuthResponse>.Failure(linkResult.Error!);
            }

            _identities.Add(linkResult.Value!);
        }

        var withRoles = await _users.GetWithRolesAsync(user.Id, user.TenantId, ct);
        var roles = withRoles?.Roles ?? Array.Empty<Role>();
        var roleCodes = roles.Select(r => r.Code).ToList();
        var permissions = await _roles.GetPermissionCodesForRolesAsync(
            roles.Select(r => r.Id), user.TenantId, ct);

        var storeIds = await _users.GetStoreIdsAsync(user.Id, user.TenantId, ct);
        var accessToken = _tokens.CreateAccessToken(user, roleCodes, permissions, storeIds);
        var refreshToken = _tokens.CreateRefreshToken();
        var refresh = RefreshToken.Create(user.TenantId, user.Id,
            _tokens.HashRefreshToken(refreshToken),
            DateTimeOffset.UtcNow.Add(_tokens.RefreshTokenLifetime)).Value!;
        _refreshTokens.Add(refresh);

        // One SaveChanges: the JIT link (if any) and the refresh token commit
        // or roll back together.
        await _uow.SaveChangesAsync(ct);

        return Result<AuthResponse>.Success(new AuthResponse(
            accessToken, refreshToken, _tokens.AccessTokenLifetimeSeconds,
            user.Id, user.TenantId, roleCodes, permissions));
    }
}
