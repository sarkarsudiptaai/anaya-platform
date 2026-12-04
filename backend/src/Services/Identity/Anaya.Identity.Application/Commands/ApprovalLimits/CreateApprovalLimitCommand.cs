using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.Commands.ApprovalLimits;

/// <summary>Creates an approval limit for a role and document type. Unique per (tenant, role, document type).</summary>
public sealed record CreateApprovalLimitCommand(Guid RoleId, string DocumentType, decimal? MaxAmount,
    bool RequiresChecker = true) : ICommand<ApprovalLimitDto>;

public sealed class CreateApprovalLimitCommandValidator : AbstractValidator<CreateApprovalLimitCommand>
{
    public CreateApprovalLimitCommandValidator()
    {
        RuleFor(x => x.RoleId).NotEmpty();
        RuleFor(x => x.DocumentType).NotEmpty().MaximumLength(64);
        RuleFor(x => x.MaxAmount).GreaterThanOrEqualTo(0).When(x => x.MaxAmount is not null);
    }
}

public sealed class CreateApprovalLimitCommandHandler
    : IRequestHandler<CreateApprovalLimitCommand, Result<ApprovalLimitDto>>
{
    private readonly IRoleRepository _roles;
    private readonly IRepository<ApprovalLimit> _limits;
    private readonly IUnitOfWork _uow;
    private readonly ITenantProvider _tenant;

    public CreateApprovalLimitCommandHandler(
        IRoleRepository roles,
        IRepository<ApprovalLimit> limits,
        IUnitOfWork uow,
        ITenantProvider tenant)
    {
        _roles = roles;
        _limits = limits;
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<ApprovalLimitDto>> Handle(CreateApprovalLimitCommand cmd, CancellationToken ct)
    {
        if (await _roles.GetByIdAsync(cmd.RoleId, ct) is null)
        {
            return Result<ApprovalLimitDto>.Failure(Errors.NotFound($"Role {cmd.RoleId}"));
        }

        if (await _limits.ExistsAsync(a => a.RoleId == cmd.RoleId && a.DocumentType == cmd.DocumentType, ct))
        {
            return Result<ApprovalLimitDto>.Failure(
                Errors.Conflict($"An approval limit already exists for this role and document type."));
        }

        var created = ApprovalLimit.Create(_tenant.TenantId, cmd.RoleId, cmd.DocumentType,
            cmd.MaxAmount, cmd.RequiresChecker);
        if (created.IsFailure)
        {
            return Result<ApprovalLimitDto>.Failure(created.Error!);
        }

        var limit = created.Value!;
        _limits.Add(limit);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<ApprovalLimitDto>.Failure(
                Errors.Conflict($"An approval limit already exists for this role and document type."));
        }

        return Result<ApprovalLimitDto>.Success(ApprovalLimitDto.From(limit));
    }
}
