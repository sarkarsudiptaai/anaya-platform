using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.ApprovalLimits;

/// <summary>Changes an approval limit's amount / checker requirement. The role and document type never change.</summary>
public sealed record UpdateApprovalLimitCommand(Guid ApprovalLimitId, decimal? MaxAmount, bool RequiresChecker)
    : ICommand<ApprovalLimitDto>;

public sealed class UpdateApprovalLimitCommandValidator : AbstractValidator<UpdateApprovalLimitCommand>
{
    public UpdateApprovalLimitCommandValidator()
    {
        RuleFor(x => x.ApprovalLimitId).NotEmpty();
        RuleFor(x => x.MaxAmount).GreaterThanOrEqualTo(0).When(x => x.MaxAmount is not null);
    }
}

public sealed class UpdateApprovalLimitCommandHandler
    : IRequestHandler<UpdateApprovalLimitCommand, Result<ApprovalLimitDto>>
{
    private readonly IRepository<ApprovalLimit> _limits;
    private readonly IUnitOfWork _uow;

    public UpdateApprovalLimitCommandHandler(IRepository<ApprovalLimit> limits, IUnitOfWork uow)
    {
        _limits = limits;
        _uow = uow;
    }

    public async Task<Result<ApprovalLimitDto>> Handle(UpdateApprovalLimitCommand cmd, CancellationToken ct)
    {
        var limit = await _limits.GetByIdAsync(cmd.ApprovalLimitId, ct);
        if (limit is null)
        {
            return Result<ApprovalLimitDto>.Failure(Errors.NotFound($"Approval limit {cmd.ApprovalLimitId}"));
        }

        var updated = limit.Update(cmd.MaxAmount, cmd.RequiresChecker);
        if (updated.IsFailure)
        {
            return Result<ApprovalLimitDto>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ApprovalLimitDto>.Success(ApprovalLimitDto.From(limit));
    }
}
