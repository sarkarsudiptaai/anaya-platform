using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Users;

/// <summary>
/// Slice A: reactivates an INACTIVE user (deactivate had no inverse — a
/// mistaken deactivation was permanent). INVITED users cannot be
/// reactivated this way; they complete invitation. Outbox
/// <c>IdentityUserReactivated</c>. Old refresh tokens are not revived:
/// the user signs in fresh.
/// </summary>
public sealed record ReactivateUserCommand(Guid UserId) : ICommand;

public sealed class ReactivateUserCommandValidator : AbstractValidator<ReactivateUserCommand>
{
    public ReactivateUserCommandValidator() => RuleFor(x => x.UserId).NotEmpty();
}

public sealed class ReactivateUserCommandHandler : IRequestHandler<ReactivateUserCommand, Result>
{
    private readonly IUserRepository _users;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ReactivateUserCommandHandler(IUserRepository users, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _users = users; _uow = uow; _outbox = outbox; _tenant = tenant;
    }

    public async Task<Result> Handle(ReactivateUserCommand cmd, CancellationToken ct)
    {
        var user = await _users.GetByIdAsync(cmd.UserId, ct);
        if (user is null)
            return Result.Failure(Errors.NotFound($"User {cmd.UserId}"));
        if (user.Status == User.Active)
            return Result.Failure(Errors.Conflict("User is already active."));
        if (user.Status == User.Invited)
            return Result.Failure(Errors.Conflict(
                "An INVITED user completes invitation; reactivate applies to INACTIVE users."));
        user.Activate();
        await _outbox.AddAsync("User", user.Id, nameof(IdentityUserReactivated),
            new IdentityUserReactivated(_tenant.TenantId, user.Id, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
