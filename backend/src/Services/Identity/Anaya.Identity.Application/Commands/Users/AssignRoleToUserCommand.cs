using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.Commands.Users;

/// <summary>Assigns a role to a user. Outbox <c>IdentityUserRolesChanged</c>.</summary>
public sealed record AssignRoleToUserCommand(Guid UserId, Guid RoleId) : ICommand;

public sealed class AssignRoleToUserCommandValidator : AbstractValidator<AssignRoleToUserCommand>
{
    public AssignRoleToUserCommandValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.RoleId).NotEmpty();
    }
}

public sealed class AssignRoleToUserCommandHandler : IRequestHandler<AssignRoleToUserCommand, Result>
{
    private readonly IUserRepository _users;
    private readonly IRoleRepository _roles;
    private readonly IRepository<UserRole> _userRoles;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public AssignRoleToUserCommandHandler(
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

    public async Task<Result> Handle(AssignRoleToUserCommand cmd, CancellationToken ct)
    {
        if (await _users.GetByIdAsync(cmd.UserId, ct) is null)
        {
            return Result.Failure(Errors.NotFound($"User {cmd.UserId}"));
        }

        if (await _roles.GetByIdAsync(cmd.RoleId, ct) is null)
        {
            return Result.Failure(Errors.NotFound($"Role {cmd.RoleId}"));
        }

        if (await _userRoles.ExistsAsync(ur => ur.UserId == cmd.UserId && ur.RoleId == cmd.RoleId, ct))
        {
            return Result.Failure(Errors.Conflict("User already has this role."));
        }

        _userRoles.Add(UserRole.Create(_tenant.TenantId, cmd.UserId, cmd.RoleId).Value!);
        await _outbox.AddAsync("User", cmd.UserId, nameof(IdentityUserRolesChanged),
            new IdentityUserRolesChanged(_tenant.TenantId, cmd.UserId, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result.Failure(Errors.Conflict("User already has this role."));
        }

        return Result.Success();
    }
}
