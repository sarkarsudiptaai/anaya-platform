using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.Suppliers;

/// <summary>
/// Guarded hard delete: a supplier with purchase orders cannot be deleted
/// (409 Conflict). No outbox event.
/// </summary>
public sealed record DeleteSupplierCommand(Guid SupplierId) : ICommand;

public sealed class DeleteSupplierCommandValidator : AbstractValidator<DeleteSupplierCommand>
{
    public DeleteSupplierCommandValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty();
    }
}

public sealed class DeleteSupplierCommandHandler : IRequestHandler<DeleteSupplierCommand, Result>
{
    private readonly ISupplierRepository _suppliers;
    private readonly IPurchaseOrderRepository _orders;
    private readonly IUnitOfWork _uow;

    public DeleteSupplierCommandHandler(ISupplierRepository suppliers, IPurchaseOrderRepository orders, IUnitOfWork uow)
    {
        _suppliers = suppliers;
        _orders = orders;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteSupplierCommand cmd, CancellationToken ct)
    {
        var supplier = await _suppliers.GetByIdAsync(cmd.SupplierId, ct);
        if (supplier is null)
        {
            return Result.Failure(Errors.NotFound($"Supplier {cmd.SupplierId} was not found."));
        }

        if (await _orders.ExistsAsync(o => o.SupplierId == cmd.SupplierId, ct))
        {
            return Result.Failure(Errors.Conflict("Supplier has purchase orders and cannot be deleted."));
        }

        _suppliers.Remove(supplier);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
