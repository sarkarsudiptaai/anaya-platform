using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.Commands.Users;

/// <summary>
/// Creates a user (ACTIVE) + optional role assignments in
/// one SaveChanges. Outbox <c>IdentityUserCreated</c>. Email must be unique
/// (the pre-check is tenant-scoped; the 23505 fallback covers the global race).
/// No credential of any kind is stored — the user signs in with OAuth afterwards
/// and the provider subject links to the user on first login by email match.
/// </summary>
public sealed record RegisterUserCommand(
    string Email,
    string? FullName,
    string? Phone,
    IReadOnlyList<Guid>? RoleIds) : ICommand<UserDto>;

public sealed class RegisterUserCommandValidator : AbstractValidator<RegisterUserCommand>
{
    public RegisterUserCommandValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(200);
        RuleFor(x => x.FullName).MaximumLength(200).When(x => x.FullName is not null);
        RuleFor(x => x.Phone).MaximumLength(20).When(x => x.Phone is not null);
        RuleForEach(x => x.RoleIds ?? Array.Empty<Guid>()).NotEmpty();
    }
}

public sealed class RegisterUserCommandHandler : IRequestHandler<RegisterUserCommand, Result<UserDto>>
{
    private readonly IUserRepository _users;
    private readonly IRoleRepository _roles;
    private readonly IRepository<UserRole> _userRoles;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RegisterUserCommandHandler(
        IUserRepository users,
        IRoleRepository roles,
        IRepository<UserRole> userRoles,
        IUnitOfWork uow,
        IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _users = users;
        _roles = roles;
        _userRoles = userRoles;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<UserDto>> Handle(RegisterUserCommand cmd, CancellationToken ct)
    {
        if (await _users.ExistsAsync(u => u.Email == cmd.Email, ct))
        {
            return Result<UserDto>.Failure(Errors.Conflict($"Email '{cmd.Email}' is already registered."));
        }

        var roleIds = cmd.RoleIds ?? Array.Empty<Guid>();
        var assignedRoles = new List<Role>();
        foreach (var roleId in roleIds)
        {
            var role = await _roles.GetByIdAsync(roleId, ct);
            if (role is null)
            {
                return Result<UserDto>.Failure(Errors.NotFound($"Role {roleId}"));
            }

            assignedRoles.Add(role);
        }

        var userResult = User.Create(_tenant.TenantId, cmd.Email, cmd.FullName, cmd.Phone);
        if (userResult.IsFailure)
        {
            return Result<UserDto>.Failure(userResult.Error!);
        }

        var user = userResult.Value!;
        _users.Add(user);

        foreach (var role in assignedRoles)
        {
            _userRoles.Add(UserRole.Create(_tenant.TenantId, user.Id, role.Id).Value!);
        }

        await _outbox.AddAsync("User", user.Id, nameof(IdentityUserCreated),
            new IdentityUserCreated(_tenant.TenantId, user.Id, user.Email, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<UserDto>.Failure(Errors.Conflict($"Email '{cmd.Email}' is already registered."));
        }

        var roleCodes = assignedRoles.Select(r => r.Code).ToList();
        var permissions = await _roles.GetPermissionCodesForRolesAsync(roleIds, _tenant.TenantId, ct);
        return Result<UserDto>.Success(UserDto.From(user, roleCodes, permissions));
    }
}
