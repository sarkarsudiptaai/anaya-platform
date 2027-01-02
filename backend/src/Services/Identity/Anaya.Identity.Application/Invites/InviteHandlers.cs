using System.Security.Cryptography;
using System.Text;
using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Services;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.Invites;

/// <summary>
/// Team invites (2027-01-02 GTM slice). Dev/manual flow: admin creates an
/// invite, receives the raw token ONCE (only SHA-256 hash stored), shares it
/// by hand because email/Keycloak delivery is NOT_CONFIGURED (see
/// IInviteDeliveryAdapter). Accept links the invited email to a local user
/// with the invited roles; sign-in itself stays OAuth email-match, no
/// password is ever stored.
/// </summary>

public sealed record InviteDto(
    Guid Id, Guid TenantId, string Email, string? FullName,
    IReadOnlyList<Guid> RoleIds, string Status, string DeliveryStatus,
    DateTimeOffset ExpiresAt, DateTimeOffset? AcceptedAt, DateTimeOffset CreatedAt)
{
    public static InviteDto From(UserInvite i) =>
        new(i.Id, i.TenantId, i.Email, i.FullName, i.RoleIds, i.Status,
            i.DeliveryStatus, i.ExpiresAt, i.AcceptedAt, i.CreatedAt);
}

/// <summary>Create response: the ONLY time the raw token is visible.</summary>
public sealed record CreateInviteResultDto(
    InviteDto Invite, string RawToken, string DeliveryStatus, string DeliveryDetail);

public sealed record AcceptInviteResultDto(
    Guid UserId, Guid TenantId, string TenantCode, string Email, string Status,
    IReadOnlyList<string> RoleCodes, string LoginLinking);

public static class InviteTokens
{
    public static string NewRawToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string rawToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken.Trim())));
}

public sealed record CreateInviteCommand(
    string Email, string? FullName, IReadOnlyList<Guid>? RoleIds, int ValidDays, Guid? ActorId)
    : ICommand<CreateInviteResultDto>;

public sealed class CreateInviteCommandValidator : AbstractValidator<CreateInviteCommand>
{
    public CreateInviteCommandValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(200);
        RuleFor(x => x.FullName).MaximumLength(200).When(x => x.FullName is not null);
        RuleFor(x => x.ValidDays).InclusiveBetween(1, 30);
    }
}

public sealed class CreateInviteCommandHandler(
    IIdentityDbContext db, ITenantProvider tenant, IInviteDeliveryAdapter delivery)
    : IRequestHandler<CreateInviteCommand, Result<CreateInviteResultDto>>
{
    public async Task<Result<CreateInviteResultDto>> Handle(CreateInviteCommand cmd, CancellationToken ct)
    {
        var email = cmd.Email.Trim().ToLowerInvariant();
        var roleIds = (cmd.RoleIds ?? Array.Empty<Guid>()).Distinct().ToList();
        if (roleIds.Count > 0)
        {
            var found = await db.Roles.CountAsync(r => roleIds.Contains(r.Id), ct);
            if (found != roleIds.Count)
                return Result<CreateInviteResultDto>.Failure(
                    Errors.Validation("One or more role ids do not exist in this tenant."));
        }
        // Supersede any still-pending invite for the same email in this tenant.
        var prior = await db.UserInvites
            .Where(i => i.Email == email && i.Status == UserInvite.Pending).ToListAsync(ct);
        foreach (var old in prior) old.Revoke(cmd.ActorId);

        var rawToken = InviteTokens.NewRawToken();
        var created = UserInvite.Create(tenant.TenantId, email, cmd.FullName, roleIds,
            InviteTokens.Hash(rawToken), cmd.ValidDays, cmd.ActorId);
        if (created.IsFailure) return Result<CreateInviteResultDto>.Failure(created.Error!);
        var invite = created.Value!;

        var delivered = await delivery.DeliverAsync(
            tenant.TenantId, email, rawToken, invite.ExpiresAt, ct);
        invite.MarkDelivery(delivered.Status == InviteDeliveryResult.Sent
            ? InviteDeliveryResult.Sent : InviteDeliveryResult.NotConfigured);
        db.UserInvites.Add(invite);
        await db.SaveChangesAsync(ct);
        return Result<CreateInviteResultDto>.Success(new CreateInviteResultDto(
            InviteDto.From(invite), rawToken, invite.DeliveryStatus, delivered.Detail));
    }
}

public sealed record ListInvitesQuery(PaginationParams Paging) : IQuery<PagedResult<InviteDto>>;

public sealed class ListInvitesQueryHandler(IIdentityDbContext db)
    : IRequestHandler<ListInvitesQuery, Result<PagedResult<InviteDto>>>
{
    public async Task<Result<PagedResult<InviteDto>>> Handle(ListInvitesQuery q, CancellationToken ct)
    {
        var query = db.UserInvites.AsNoTracking();
        var total = await query.LongCountAsync(ct);
        var items = await query.OrderByDescending(i => i.CreatedAt)
            .Skip((q.Paging.NormalizedPage - 1) * q.Paging.NormalizedPageSize)
            .Take(q.Paging.NormalizedPageSize).ToListAsync(ct);
        return Result<PagedResult<InviteDto>>.Success(new PagedResult<InviteDto>(
            items.Select(InviteDto.From).ToList(),
            q.Paging.NormalizedPage, q.Paging.NormalizedPageSize, total));
    }
}

public sealed record RevokeInviteCommand(Guid InviteId, Guid? ActorId) : ICommand<InviteDto>;

public sealed class RevokeInviteCommandHandler(IIdentityDbContext db)
    : IRequestHandler<RevokeInviteCommand, Result<InviteDto>>
{
    public async Task<Result<InviteDto>> Handle(RevokeInviteCommand cmd, CancellationToken ct)
    {
        var invite = await db.UserInvites.FirstOrDefaultAsync(i => i.Id == cmd.InviteId, ct);
        if (invite is null) return Result<InviteDto>.Failure(Errors.NotFound($"Invite {cmd.InviteId}"));
        var result = invite.Revoke(cmd.ActorId);
        if (result.IsFailure) return Result<InviteDto>.Failure(result.Error!);
        await db.SaveChangesAsync(ct);
        return Result<InviteDto>.Success(InviteDto.From(invite));
    }
}

/// <summary>Anonymous accept: token + invited email must both match. Creates
/// the user (ACTIVE) or activates an INVITED/INACTIVE user in that tenant,
/// assigns invited roles idempotently. Email already belonging to another
/// tenant is a conflict (users.email is globally unique today).</summary>
public sealed record AcceptInviteCommand(string Token, string Email) : ICommand<AcceptInviteResultDto>;

public sealed class AcceptInviteCommandValidator : AbstractValidator<AcceptInviteCommand>
{
    public AcceptInviteCommandValidator()
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(200);
    }
}

public sealed class AcceptInviteCommandHandler(IIdentityDbContext db)
    : IRequestHandler<AcceptInviteCommand, Result<AcceptInviteResultDto>>
{
    public async Task<Result<AcceptInviteResultDto>> Handle(AcceptInviteCommand cmd, CancellationToken ct)
    {
        var email = cmd.Email.Trim().ToLowerInvariant();
        var hash = InviteTokens.Hash(cmd.Token);
        // Anonymous + cross-tenant by design: the token hash is the credential.
        var invite = await db.UserInvites.IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.TokenHash == hash, ct);
        if (invite is null || !string.Equals(invite.Email, email, StringComparison.OrdinalIgnoreCase))
            return Result<AcceptInviteResultDto>.Failure(
                Errors.Unauthorized("Invite token/email do not match."));
        if (!invite.IsAcceptable(DateTimeOffset.UtcNow))
            return Result<AcceptInviteResultDto>.Failure(
                Errors.Conflict($"Invite is {invite.Status.ToLowerInvariant()} or expired; ask an admin for a new invite."));

        var tenantRow = await db.Tenants.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == invite.TenantId, ct);
        if (tenantRow is null)
            return Result<AcceptInviteResultDto>.Failure(Errors.NotFound("Tenant"));
        if (tenantRow.Status == Tenant.Suspended)
            return Result<AcceptInviteResultDto>.Failure(
                Errors.Forbidden("This tenant is suspended; contact the platform owner."));

        var user = await db.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Email.ToLower() == email, ct);
        if (user is not null && user.TenantId != invite.TenantId)
            return Result<AcceptInviteResultDto>.Failure(Errors.Conflict(
                "This email already belongs to another tenant."));
        if (user is null)
        {
            var created = User.Create(invite.TenantId, email, invite.FullName, null, User.Active);
            if (created.IsFailure) return Result<AcceptInviteResultDto>.Failure(created.Error!);
            user = created.Value!;
            db.Users.Add(user);
        }
        else if (user.Status != User.Active)
        {
            user.Activate();
        }

        var roleIds = invite.RoleIds;
        var roles = roleIds.Count == 0
            ? new List<Role>()
            : await db.Roles.IgnoreQueryFilters()
                .Where(r => r.TenantId == invite.TenantId && roleIds.Contains(r.Id)).ToListAsync(ct);
        var existingLinks = await db.UserRoles.IgnoreQueryFilters()
            .Where(ur => ur.UserId == user.Id).Select(ur => ur.RoleId).ToListAsync(ct);
        foreach (var role in roles.Where(r => !existingLinks.Contains(r.Id)))
            db.UserRoles.Add(UserRole.Create(invite.TenantId, user.Id, role.Id).Value!);

        invite.MarkAccepted(user.Id);
        await db.SaveChangesAsync(ct);
        return Result<AcceptInviteResultDto>.Success(new AcceptInviteResultDto(
            user.Id, invite.TenantId, tenantRow.Code, user.Email, user.Status,
            roles.Select(r => r.Code).ToList(),
            "email-match-on-first-oauth-login"));
    }
}
