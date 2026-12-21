using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Users;

/// <summary>Changes a user's name/phone. Email never changes through this command.</summary>
public sealed record UpdateUserCommand(Guid UserId, string? FullName, string? Phone) : ICommand<UserDto>;

public sealed class UpdateUserCommandValidator : AbstractValidator<UpdateUserCommand>
{
    public UpdateUserCommandValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.FullName).MaximumLength(200).When(x => x.FullName is not null);
        RuleFor(x => x.Phone).MaximumLength(20).When(x => x.Phone is not null);
    }
}

public sealed class UpdateUserCommandHandler : IRequestHandler<UpdateUserCommand, Result<UserDto>>
{
    private readonly IUserRepository _users;
    private readonly IRoleRepository _roles;
    private readonly IUnitOfWork _uow;

    public UpdateUserCommandHandler(IUserRepository users, IRoleRepository roles, IUnitOfWork uow)
    {
        _users = users;
        _roles = roles;
        _uow = uow;
    }

    public async Task<Result<UserDto>> Handle(UpdateUserCommand cmd, CancellationToken ct)
    {
        var user = await _users.GetByIdAsync(cmd.UserId, ct);
        if (user is null)
        {
            return Result<UserDto>.Failure(Errors.NotFound($"User {cmd.UserId}"));
        }

        var updated = user.Update(cmd.FullName, cmd.Phone);
        if (updated.IsFailure)
        {
            return Result<UserDto>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);

        var withRoles = await _users.GetWithRolesAsync(cmd.UserId, user.TenantId, ct);
        var roleCodes = withRoles?.Roles.Select(r => r.Code).ToList() ?? new List<string>();
        var permissions = await _roles.GetPermissionCodesForRolesAsync(
            withRoles?.Roles.Select(r => r.Id) ?? Array.Empty<Guid>(), user.TenantId, ct);
        return Result<UserDto>.Success(UserDto.From(user, roleCodes, permissions));
    }
}
