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
/// Rotates a refresh token: the old token is marked revoked (pointing at the new
/// one) and a new pair is issued. Reuse detection: presenting an already-rotated
/// token means possible theft — every refresh token for that user is revoked and
/// the call returns Unauthorized. No outbox event — token issuance is internal.
/// </summary>
public sealed record RefreshTokenCommand(string RefreshToken) : ICommand<AuthResponse>;

public sealed class RefreshTokenCommandValidator : AbstractValidator<RefreshTokenCommand>
{
    public RefreshTokenCommandValidator()
    {
        RuleFor(x => x.RefreshToken).NotEmpty();
    }
}

public sealed class RefreshTokenCommandHandler : IRequestHandler<RefreshTokenCommand, Result<AuthResponse>>
{
    private static readonly Error InvalidToken = Errors.Unauthorized("Invalid refresh token.");

    private readonly IRefreshTokenRepository _refreshTokens;
    private readonly IUserRepository _users;
    private readonly IRoleRepository _roles;
    private readonly IUnitOfWork _uow;
    private readonly IJwtTokenService _tokens;

    public RefreshTokenCommandHandler(
        IRefreshTokenRepository refreshTokens,
        IUserRepository users,
        IRoleRepository roles,
        IUnitOfWork uow,
        IJwtTokenService tokens)
    {
        _refreshTokens = refreshTokens;
        _users = users;
        _roles = roles;
        _uow = uow;
        _tokens = tokens;
    }

    public async Task<Result<AuthResponse>> Handle(RefreshTokenCommand cmd, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var token = await _refreshTokens.GetByTokenHashAsync(_tokens.HashRefreshToken(cmd.RefreshToken), ct);
        if (token is null)
        {
            return Result<AuthResponse>.Failure(InvalidToken);
        }

        if (token.IsRevoked)
        {
            if (token.ReplacedByTokenId is not null)
            {
                // Reuse of a rotated token: possible theft — revoke everything for this user.
                await _refreshTokens.RevokeAllForUserAsync(token.UserId, ct);
                await _uow.SaveChangesAsync(ct);
            }

            return Result<AuthResponse>.Failure(InvalidToken);
        }

        if (token.IsExpired(now))
        {
            return Result<AuthResponse>.Failure(InvalidToken);
        }

        var user = await _users.GetByIdUnfilteredAsync(token.UserId, ct);
        if (user is null || user.Status != User.Active)
        {
            return Result<AuthResponse>.Failure(InvalidToken);
        }

        var newRefreshToken = _tokens.CreateRefreshToken();
        var replacement = RefreshToken.Create(user.TenantId, user.Id,
            _tokens.HashRefreshToken(newRefreshToken), now.Add(_tokens.RefreshTokenLifetime)).Value!;
        _refreshTokens.Add(replacement);

        var revoked = token.Revoke(now, replacement.Id);
        if (revoked.IsFailure)
        {
            return Result<AuthResponse>.Failure(revoked.Error!);
        }

        await _uow.SaveChangesAsync(ct);

        var withRoles = await _users.GetWithRolesAsync(user.Id, user.TenantId, ct);
        var roles = withRoles?.Roles ?? Array.Empty<Role>();
        var roleCodes = roles.Select(r => r.Code).ToList();
        var permissions = await _roles.GetPermissionCodesForRolesAsync(
            roles.Select(r => r.Id), user.TenantId, ct);

        var storeIds = await _users.GetStoreIdsAsync(user.Id, user.TenantId, ct);
        var accessToken = _tokens.CreateAccessToken(user, roleCodes, permissions, storeIds);
        return Result<AuthResponse>.Success(new AuthResponse(
            accessToken, newRefreshToken, _tokens.AccessTokenLifetimeSeconds,
            user.Id, user.TenantId, roleCodes, permissions));
    }
}
