using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.Suppliers;

/// <summary>Deactivation is a state change, not a delete: purchase orders keep pointing at the supplier.</summary>
public sealed record DeactivateSupplierCommand(Guid SupplierId) : ICommand<SupplierResponse>;

public sealed class DeactivateSupplierCommandValidator : AbstractValidator<DeactivateSupplierCommand>
{
    public DeactivateSupplierCommandValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty();
    }
}

public sealed class DeactivateSupplierCommandHandler : IRequestHandler<DeactivateSupplierCommand, Result<SupplierResponse>>
{
    private readonly ISupplierRepository _suppliers;
    private readonly IUnitOfWork _uow;

    public DeactivateSupplierCommandHandler(ISupplierRepository suppliers, IUnitOfWork uow)
    {
        _suppliers = suppliers;
        _uow = uow;
    }

    public async Task<Result<SupplierResponse>> Handle(DeactivateSupplierCommand cmd, CancellationToken ct)
    {
        var supplier = await _suppliers.GetByIdAsync(cmd.SupplierId, ct);
        if (supplier is null)
        {
            return Result<SupplierResponse>.Failure(Errors.NotFound($"Supplier {cmd.SupplierId} was not found."));
        }

        supplier.Deactivate();
        await _uow.SaveChangesAsync(ct);
        return Result<SupplierResponse>.Success(SupplierResponse.From(supplier));
    }
}
