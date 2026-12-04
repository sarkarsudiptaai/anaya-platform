using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.Commands.Roles;

/// <summary>Creates a role. Outbox <c>IdentityRoleCreated</c>.</summary>
public sealed record CreateRoleCommand(string Code, string Name, string? Description) : ICommand<RoleDto>;

public sealed class CreateRoleCommandValidator : AbstractValidator<CreateRoleCommand>
{
    public CreateRoleCommandValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(500).When(x => x.Description is not null);
    }
}

public sealed class CreateRoleCommandHandler : IRequestHandler<CreateRoleCommand, Result<RoleDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateRoleCommandHandler(IRoleRepository roles, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _roles = roles;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<RoleDto>> Handle(CreateRoleCommand cmd, CancellationToken ct)
    {
        if (await _roles.ExistsAsync(r => r.Code == cmd.Code, ct))
        {
            return Result<RoleDto>.Failure(Errors.Conflict($"Role code '{cmd.Code}' already exists."));
        }

        var created = Role.Create(_tenant.TenantId, cmd.Code, cmd.Name, cmd.Description);
        if (created.IsFailure)
        {
            return Result<RoleDto>.Failure(created.Error!);
        }

        var role = created.Value!;
        _roles.Add(role);
        await _outbox.AddAsync("Role", role.Id, nameof(IdentityRoleCreated),
            new IdentityRoleCreated(_tenant.TenantId, role.Id, role.Code, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<RoleDto>.Failure(Errors.Conflict($"Role code '{cmd.Code}' already exists."));
        }

        return Result<RoleDto>.Success(RoleDto.From(role));
    }
}
