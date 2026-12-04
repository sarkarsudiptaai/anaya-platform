using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Application.Services;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Auth;

/// <summary>
/// Revokes the presented refresh token. Best-effort and idempotent: an unknown
/// or already-revoked token still returns success. No outbox event — token
/// issuance is internal.
/// </summary>
public sealed record LogoutCommand(string RefreshToken) : ICommand;

public sealed class LogoutCommandValidator : AbstractValidator<LogoutCommand>
{
    public LogoutCommandValidator()
    {
        RuleFor(x => x.RefreshToken).NotEmpty();
    }
}

public sealed class LogoutCommandHandler : IRequestHandler<LogoutCommand, Result>
{
    private readonly IRefreshTokenRepository _refreshTokens;
    private readonly IUnitOfWork _uow;
    private readonly IJwtTokenService _tokens;

    public LogoutCommandHandler(IRefreshTokenRepository refreshTokens, IUnitOfWork uow, IJwtTokenService tokens)
    {
        _refreshTokens = refreshTokens;
        _uow = uow;
        _tokens = tokens;
    }

    public async Task<Result> Handle(LogoutCommand cmd, CancellationToken ct)
    {
        var token = await _refreshTokens.GetByTokenHashAsync(_tokens.HashRefreshToken(cmd.RefreshToken), ct);
        if (token is not null && !token.IsRevoked)
        {
            token.Revoke(DateTimeOffset.UtcNow);
            await _uow.SaveChangesAsync(ct);
        }

        return Result.Success();
    }
}
