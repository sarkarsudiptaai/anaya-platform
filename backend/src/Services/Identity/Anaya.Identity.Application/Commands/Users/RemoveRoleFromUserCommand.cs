using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Users;

/// <summary>Removes a role from a user. Outbox <c>IdentityUserRolesChanged</c>.</summary>
public sealed record RemoveRoleFromUserCommand(Guid UserId, Guid RoleId) : ICommand;

public sealed class RemoveRoleFromUserCommandValidator : AbstractValidator<RemoveRoleFromUserCommand>
{
    public RemoveRoleFromUserCommandValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.RoleId).NotEmpty();
    }
}

public sealed class RemoveRoleFromUserCommandHandler : IRequestHandler<RemoveRoleFromUserCommand, Result>
{
    private readonly IUserRepository _users;
    private readonly IRepository<UserRole> _userRoles;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RemoveRoleFromUserCommandHandler(
        IUserRepository users,
        IRepository<UserRole> userRoles,
        IUnitOfWork uow,
        IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _users = users;
        _userRoles = userRoles;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result> Handle(RemoveRoleFromUserCommand cmd, CancellationToken ct)
    {
        if (await _users.GetByIdAsync(cmd.UserId, ct) is null)
        {
            return Result.Failure(Errors.NotFound($"User {cmd.UserId}"));
        }

        var page = await _userRoles.ListAsync(
            ur => ur.UserId == cmd.UserId && ur.RoleId == cmd.RoleId,
            new PaginationParams(1, 1), ct);
        var link = page.Items.FirstOrDefault();
        if (link is null)
        {
            return Result.Failure(Errors.NotFound($"User {cmd.UserId} does not have role {cmd.RoleId}."));
        }

        _userRoles.Remove(link);
        await _outbox.AddAsync("User", cmd.UserId, nameof(IdentityUserRolesChanged),
            new IdentityUserRolesChanged(_tenant.TenantId, cmd.UserId, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
