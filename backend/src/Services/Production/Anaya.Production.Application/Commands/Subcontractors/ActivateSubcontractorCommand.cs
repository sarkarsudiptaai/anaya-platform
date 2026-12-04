using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.Subcontractors;

/// <summary>Activates an INACTIVE subcontractor: new subcontract orders may be raised again.</summary>
public sealed record ActivateSubcontractorCommand(Guid SubcontractorId) : ICommand<SubcontractorResponse>;

public sealed class ActivateSubcontractorCommandValidator : AbstractValidator<ActivateSubcontractorCommand>
{
    public ActivateSubcontractorCommandValidator()
    {
        RuleFor(x => x.SubcontractorId).NotEmpty();
    }
}

public sealed class ActivateSubcontractorCommandHandler : IRequestHandler<ActivateSubcontractorCommand, Result<SubcontractorResponse>>
{
    private readonly ISubcontractorRepository _subcontractors;
    private readonly IUnitOfWork _uow;

    public ActivateSubcontractorCommandHandler(ISubcontractorRepository subcontractors, IUnitOfWork uow)
    {
        _subcontractors = subcontractors;
        _uow = uow;
    }

    public async Task<Result<SubcontractorResponse>> Handle(ActivateSubcontractorCommand cmd, CancellationToken ct)
    {
        var subcontractor = await _subcontractors.GetByIdAsync(cmd.SubcontractorId, ct);
        if (subcontractor is null)
        {
            return Result<SubcontractorResponse>.Failure(Errors.NotFound($"Subcontractor {cmd.SubcontractorId} was not found."));
        }

        var activated = subcontractor.Activate();
        if (activated.IsFailure)
        {
            return Result<SubcontractorResponse>.Failure(activated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SubcontractorResponse>.Success(SubcontractorResponse.From(subcontractor));
    }
}
