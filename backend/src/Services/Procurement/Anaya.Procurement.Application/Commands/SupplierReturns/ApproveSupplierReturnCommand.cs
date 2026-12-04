using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.SupplierReturns;

/// <summary>Approves a DRAFT return. No outbox event — stock moves only on completion.</summary>
public sealed record ApproveSupplierReturnCommand(Guid SupplierReturnId) : ICommand<SupplierReturnResponse>;

public sealed class ApproveSupplierReturnCommandValidator : AbstractValidator<ApproveSupplierReturnCommand>
{
    public ApproveSupplierReturnCommandValidator()
    {
        RuleFor(x => x.SupplierReturnId).NotEmpty();
    }
}

public sealed class ApproveSupplierReturnCommandHandler : IRequestHandler<ApproveSupplierReturnCommand, Result<SupplierReturnResponse>>
{
    private readonly ISupplierReturnRepository _returns;
    private readonly IUnitOfWork _uow;

    public ApproveSupplierReturnCommandHandler(ISupplierReturnRepository returns, IUnitOfWork uow)
    {
        _returns = returns;
        _uow = uow;
    }

    public async Task<Result<SupplierReturnResponse>> Handle(ApproveSupplierReturnCommand cmd, CancellationToken ct)
    {
        var supplierReturn = await _returns.GetByIdAsync(cmd.SupplierReturnId, ct);
        if (supplierReturn is null)
        {
            return Result<SupplierReturnResponse>.Failure(Errors.NotFound($"Supplier return {cmd.SupplierReturnId} was not found."));
        }

        var approved = supplierReturn.Approve();
        if (approved.IsFailure)
        {
            return Result<SupplierReturnResponse>.Failure(approved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SupplierReturnResponse>.Success(SupplierReturnResponse.From(supplierReturn));
    }
}
