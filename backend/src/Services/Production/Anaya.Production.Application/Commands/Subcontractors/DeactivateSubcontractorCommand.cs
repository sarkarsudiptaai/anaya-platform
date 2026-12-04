using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.Subcontractors;

/// <summary>
/// Deactivates a subcontractor: no new subcontract orders may be raised, but
/// live orders keep running to their own conclusion.
/// </summary>
public sealed record DeactivateSubcontractorCommand(Guid SubcontractorId) : ICommand<SubcontractorResponse>;

public sealed class DeactivateSubcontractorCommandValidator : AbstractValidator<DeactivateSubcontractorCommand>
{
    public DeactivateSubcontractorCommandValidator()
    {
        RuleFor(x => x.SubcontractorId).NotEmpty();
    }
}

public sealed class DeactivateSubcontractorCommandHandler : IRequestHandler<DeactivateSubcontractorCommand, Result<SubcontractorResponse>>
{
    private readonly ISubcontractorRepository _subcontractors;
    private readonly IUnitOfWork _uow;

    public DeactivateSubcontractorCommandHandler(ISubcontractorRepository subcontractors, IUnitOfWork uow)
    {
        _subcontractors = subcontractors;
        _uow = uow;
    }

    public async Task<Result<SubcontractorResponse>> Handle(DeactivateSubcontractorCommand cmd, CancellationToken ct)
    {
        var subcontractor = await _subcontractors.GetByIdAsync(cmd.SubcontractorId, ct);
        if (subcontractor is null)
        {
            return Result<SubcontractorResponse>.Failure(Errors.NotFound($"Subcontractor {cmd.SubcontractorId} was not found."));
        }

        var deactivated = subcontractor.Deactivate();
        if (deactivated.IsFailure)
        {
            return Result<SubcontractorResponse>.Failure(deactivated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SubcontractorResponse>.Success(SubcontractorResponse.From(subcontractor));
    }
}
