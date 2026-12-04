using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.Subcontractors;

/// <summary>
/// Deletes a subcontractor (guarded hard delete): a subcontractor with live
/// subcontract orders — anything not CANCELLED — cannot be deleted (409).
/// Deactivate instead, or close/cancel the orders first.
/// </summary>
public sealed record DeleteSubcontractorCommand(Guid SubcontractorId) : ICommand;

public sealed class DeleteSubcontractorCommandValidator : AbstractValidator<DeleteSubcontractorCommand>
{
    public DeleteSubcontractorCommandValidator()
    {
        RuleFor(x => x.SubcontractorId).NotEmpty();
    }
}

public sealed class DeleteSubcontractorCommandHandler : IRequestHandler<DeleteSubcontractorCommand, Result>
{
    private readonly ISubcontractorRepository _subcontractors;
    private readonly ISubcontractOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public DeleteSubcontractorCommandHandler(ISubcontractorRepository subcontractors,
        ISubcontractOrderRepository orders, IUnitOfWork uow)
    {
        _subcontractors = subcontractors;
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteSubcontractorCommand cmd, CancellationToken ct)
    {
        var subcontractor = await _subcontractors.GetByIdAsync(cmd.SubcontractorId, ct);
        if (subcontractor is null)
        {
            return Result.Failure(Errors.NotFound($"Subcontractor {cmd.SubcontractorId} was not found."));
        }

        if (await _orders.ExistsAsync(o => o.SubcontractorId == subcontractor.Id
            && o.Status != Domain.SubcontractOrder.Cancelled, ct))
        {
            return Result.Failure(Errors.Conflict(
                "Subcontractor has live subcontract orders and cannot be deleted."));
        }

        _subcontractors.Remove(subcontractor);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
