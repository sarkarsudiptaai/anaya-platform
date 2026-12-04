using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Tenants;

/// <summary>Renames a tenant / changes its subdomain. No outbox event is defined for tenant updates.</summary>
public sealed record UpdateTenantCommand(Guid TenantId, string Name, string? Subdomain) : ICommand<TenantDto>;

public sealed class UpdateTenantCommandValidator : AbstractValidator<UpdateTenantCommand>
{
    public UpdateTenantCommandValidator()
    {
        RuleFor(x => x.TenantId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Subdomain).MaximumLength(64).When(x => x.Subdomain is not null);
    }
}

public sealed class UpdateTenantCommandHandler : IRequestHandler<UpdateTenantCommand, Result<TenantDto>>
{
    private readonly IRepository<Tenant> _tenants;
    private readonly IUnitOfWork _uow;

    public UpdateTenantCommandHandler(IRepository<Tenant> tenants, IUnitOfWork uow)
    {
        _tenants = tenants;
        _uow = uow;
    }

    public async Task<Result<TenantDto>> Handle(UpdateTenantCommand cmd, CancellationToken ct)
    {
        var tenant = await _tenants.GetByIdAsync(cmd.TenantId, ct);
        if (tenant is null)
        {
            return Result<TenantDto>.Failure(Errors.NotFound($"Tenant {cmd.TenantId}"));
        }

        if (cmd.Subdomain is not null && cmd.Subdomain != tenant.Subdomain
            && await _tenants.ExistsAsync(t => t.Subdomain == cmd.Subdomain, ct))
        {
            return Result<TenantDto>.Failure(Errors.Conflict($"Subdomain '{cmd.Subdomain}' already exists."));
        }

        var updated = tenant.Update(cmd.Name, cmd.Subdomain);
        if (updated.IsFailure)
        {
            return Result<TenantDto>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<TenantDto>.Success(TenantDto.From(tenant));
    }
}
