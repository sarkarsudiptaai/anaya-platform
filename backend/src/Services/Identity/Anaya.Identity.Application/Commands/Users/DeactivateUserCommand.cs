using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Users;

/// <summary>
/// Deactivation is a state change, not a delete: history and tokens keep pointing
/// at the user. Outbox <c>IdentityUserDeactivated</c>. Deactivating does NOT
/// revoke the user's refresh tokens (no such rule in the blueprint) — a
/// deactivated user simply cannot log in or refresh any more.
/// </summary>
public sealed record DeactivateUserCommand(Guid UserId) : ICommand;

public sealed class DeactivateUserCommandValidator : AbstractValidator<DeactivateUserCommand>
{
    public DeactivateUserCommandValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
    }
}

public sealed class DeactivateUserCommandHandler : IRequestHandler<DeactivateUserCommand, Result>
{
    private readonly IUserRepository _users;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public DeactivateUserCommandHandler(IUserRepository users, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _users = users;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result> Handle(DeactivateUserCommand cmd, CancellationToken ct)
    {
        var user = await _users.GetByIdAsync(cmd.UserId, ct);
        if (user is null)
        {
            return Result.Failure(Errors.NotFound($"User {cmd.UserId}"));
        }

        if (user.Status == User.Inactive)
        {
            return Result.Failure(Errors.Conflict("User is already inactive."));
        }

        user.Deactivate();
        await _outbox.AddAsync("User", user.Id, nameof(IdentityUserDeactivated),
            new IdentityUserDeactivated(_tenant.TenantId, user.Id, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
