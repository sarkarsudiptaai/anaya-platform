using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Production.Application.Commands.Subcontractors;

/// <summary>
/// Registers a supplier as a subcontractor. One row per (tenant, supplier):
/// a supplier is either a subcontractor or not. The supplier itself lives in
/// Procurement — this service only records the subcontracting relationship.
/// </summary>
public sealed record CreateSubcontractorCommand(CreateSubcontractorRequest Request) : ICommand<SubcontractorResponse>;

public sealed class CreateSubcontractorCommandValidator : AbstractValidator<CreateSubcontractorCommand>
{
    public CreateSubcontractorCommandValidator()
    {
        RuleFor(x => x.Request.SupplierId).NotEmpty();
        RuleFor(x => x.Request.Capability).MaximumLength(500)
            .When(x => x.Request.Capability is not null);
    }
}

public sealed class CreateSubcontractorCommandHandler : IRequestHandler<CreateSubcontractorCommand, Result<SubcontractorResponse>>
{
    private readonly ISubcontractorRepository _subcontractors;
    private readonly IUnitOfWork _uow;

    public CreateSubcontractorCommandHandler(ISubcontractorRepository subcontractors, IUnitOfWork uow)
    {
        _subcontractors = subcontractors;
        _uow = uow;
    }

    public async Task<Result<SubcontractorResponse>> Handle(CreateSubcontractorCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _subcontractors.ExistsAsync(s => s.SupplierId == request.SupplierId, ct))
        {
            return Result<SubcontractorResponse>.Failure(Errors.Conflict(
                "This supplier is already registered as a subcontractor."));
        }

        var created = Domain.Subcontractor.Create(request.SupplierId, request.Capability);
        if (created.IsFailure)
        {
            return Result<SubcontractorResponse>.Failure(created.Error!);
        }

        var subcontractor = created.Value!;
        _subcontractors.Add(subcontractor);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<SubcontractorResponse>.Failure(Errors.Conflict(
                "This supplier is already registered as a subcontractor."));
        }

        return Result<SubcontractorResponse>.Success(SubcontractorResponse.From(subcontractor));
    }
}
