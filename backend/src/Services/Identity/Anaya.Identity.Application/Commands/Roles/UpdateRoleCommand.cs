using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Roles;

/// <summary>Renames a role / changes its description. The role code never changes. No outbox event is defined for role updates.</summary>
public sealed record UpdateRoleCommand(Guid RoleId, string Name, string? Description) : ICommand<RoleDto>;

public sealed class UpdateRoleCommandValidator : AbstractValidator<UpdateRoleCommand>
{
    public UpdateRoleCommandValidator()
    {
        RuleFor(x => x.RoleId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(500).When(x => x.Description is not null);
    }
}

public sealed class UpdateRoleCommandHandler : IRequestHandler<UpdateRoleCommand, Result<RoleDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IUnitOfWork _uow;

    public UpdateRoleCommandHandler(IRoleRepository roles, IUnitOfWork uow)
    {
        _roles = roles;
        _uow = uow;
    }

    public async Task<Result<RoleDto>> Handle(UpdateRoleCommand cmd, CancellationToken ct)
    {
        var role = await _roles.GetByIdAsync(cmd.RoleId, ct);
        if (role is null)
        {
            return Result<RoleDto>.Failure(Errors.NotFound($"Role {cmd.RoleId}"));
        }

        var updated = role.Update(cmd.Name, cmd.Description);
        if (updated.IsFailure)
        {
            return Result<RoleDto>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<RoleDto>.Success(RoleDto.From(role));
    }
}
