using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.Suppliers;

/// <summary>Updates a supplier's name and contact details. The code never changes.</summary>
public sealed record UpdateSupplierCommand(Guid SupplierId, UpdateSupplierRequest Request) : ICommand<SupplierResponse>;

public sealed class UpdateSupplierCommandValidator : AbstractValidator<UpdateSupplierCommand>
{
    public UpdateSupplierCommandValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.Gstin).MaximumLength(32).When(x => x.Request.Gstin is not null);
        RuleFor(x => x.Request.PaymentTerms).MaximumLength(200).When(x => x.Request.PaymentTerms is not null);
    }
}

public sealed class UpdateSupplierCommandHandler : IRequestHandler<UpdateSupplierCommand, Result<SupplierResponse>>
{
    private readonly ISupplierRepository _suppliers;
    private readonly IUnitOfWork _uow;

    public UpdateSupplierCommandHandler(ISupplierRepository suppliers, IUnitOfWork uow)
    {
        _suppliers = suppliers;
        _uow = uow;
    }

    public async Task<Result<SupplierResponse>> Handle(UpdateSupplierCommand cmd, CancellationToken ct)
    {
        var supplier = await _suppliers.GetByIdAsync(cmd.SupplierId, ct);
        if (supplier is null)
        {
            return Result<SupplierResponse>.Failure(Errors.NotFound($"Supplier {cmd.SupplierId} was not found."));
        }

        var updated = supplier.Update(cmd.Request.Name, cmd.Request.Gstin,
            cmd.Request.ContactJson, cmd.Request.PaymentTerms);
        if (updated.IsFailure)
        {
            return Result<SupplierResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<SupplierResponse>.Success(SupplierResponse.From(supplier));
    }
}
