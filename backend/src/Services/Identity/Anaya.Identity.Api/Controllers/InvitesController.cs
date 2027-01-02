using System.Security.Claims;
using Anaya.Identity.Application.Invites;
using Anaya.Identity.Application.Services;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Team invites (2027-01-02 GTM slice). Admin create/list/revoke need
/// identity.users.manage; accept is anonymous (token + email are the
/// credential). Delivery is NOT_CONFIGURED until an email/Keycloak-admin
/// provider is frozen — create returns the raw token once for manual
/// sharing and says so honestly.
/// Gateway paths: /identity/api/invites, /identity/api/invites/accept,
/// /identity/api/invites/status. NOTE: accept/status must be added to the
/// Gateway anonymous routes (see docs/OWNER_CONSOLE.md) or called direct.
/// </summary>
[Route("api/invites")]
public sealed class InvitesController(ISender sender, IInviteDeliveryAdapter delivery)
    : ApiControllerBase
{
    private Guid? ActorId => Guid.TryParse(
        User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value,
        out var id) ? id : null;

    public sealed record CreateInviteRequest(
        string Email, string? FullName, IReadOnlyList<Guid>? RoleIds, int ValidDays = 7);
    public sealed record AcceptInviteRequest(string Token, string Email);

    [HttpGet("status")]
    [AllowAnonymous]
    public ActionResult<object> Status() => Ok(new
    {
        inviteDelivery = delivery.Status.Status,
        detail = delivery.Status.Detail,
        loginLinking = "email-match-on-first-oauth-login",
        manualTokenFlow = true,
    });

    [HttpPost]
    [RequirePermission("identity.users.manage")]
    public async Task<ActionResult<CreateInviteResultDto>> Create(
        [FromBody] CreateInviteRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(
            new CreateInviteCommand(r.Email, r.FullName, r.RoleIds, r.ValidDays, ActorId), ct));

    [HttpGet]
    [RequirePermission("identity.users.manage")]
    public async Task<ActionResult<PagedResult<InviteDto>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await sender.Send(
            new ListInvitesQuery(new PaginationParams(page, pageSize)), ct));

    [HttpPost("{id:guid}/revoke")]
    [RequirePermission("identity.users.manage")]
    public async Task<ActionResult<InviteDto>> Revoke(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(new RevokeInviteCommand(id, ActorId), ct));

    [HttpPost("accept")]
    [AllowAnonymous]
    public async Task<ActionResult<AcceptInviteResultDto>> Accept(
        [FromBody] AcceptInviteRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new AcceptInviteCommand(r.Token, r.Email), ct));
}
