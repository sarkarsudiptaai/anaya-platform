using Anaya.Identity.Application.Commands.Auth;
using Anaya.Identity.Application.Dtos;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Sign-in and token management. Login and refresh are anonymous (there is no
/// token yet); logout requires an authenticated user. No outbox events for
/// login/refresh/logout — token issuance is internal, not a domain event for
/// other services.
/// </summary>
[AllowAnonymous]
public sealed class AuthController : ApiControllerBase
{
    private readonly ISender _sender;

    public AuthController(ISender sender)
    {
        _sender = sender;
    }

    public sealed record LoginRequest(string? AuthorizationCode, string? RedirectUri, string? IdToken);
    public sealed record RefreshRequest(string RefreshToken);
    public sealed record LogoutRequest(string RefreshToken);

    /// <summary>Sign in with an OAuth authorization code (+ redirect URI) or a provider ID token. Unknown identity and inactive users return the same generic Unauthorized — the caller cannot tell which one failed.</summary>
    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new OAuthLoginCommand(request.AuthorizationCode, request.RedirectUri, request.IdToken), ct);
        return ToActionResult(result);
    }

    /// <summary>Rotates the refresh token: the old one is revoked and a new pair is issued. Presenting an already-rotated token revokes all tokens for the user (reuse detection).</summary>
    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponse>> Refresh([FromBody] RefreshRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new RefreshTokenCommand(request.RefreshToken), ct);
        return ToActionResult(result);
    }

    /// <summary>Revokes the presented refresh token. The fallback policy requires an authenticated user here — this endpoint is NOT anonymous.</summary>
    [HttpPost("logout")]
    [Authorize]
    public async Task<ActionResult> Logout([FromBody] LogoutRequest request, CancellationToken ct)
    {
        var result = await _sender.Send(new LogoutCommand(request.RefreshToken), ct);
        return ToActionResult(result);
    }
}
