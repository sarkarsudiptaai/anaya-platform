using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Procurement.Application.Commands.Suppliers;

/// <summary>Creates a supplier. No outbox event — no other service consumes supplier creation yet.</summary>
public sealed record CreateSupplierCommand(CreateSupplierRequest Request) : ICommand<SupplierResponse>;

public sealed class CreateSupplierCommandValidator : AbstractValidator<CreateSupplierCommand>
{
    public CreateSupplierCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.Gstin).MaximumLength(32).When(x => x.Request.Gstin is not null);
        RuleFor(x => x.Request.PaymentTerms).MaximumLength(200).When(x => x.Request.PaymentTerms is not null);
    }
}

public sealed class CreateSupplierCommandHandler : IRequestHandler<CreateSupplierCommand, Result<SupplierResponse>>
{
    private readonly ISupplierRepository _suppliers;
    private readonly IUnitOfWork _uow;

    public CreateSupplierCommandHandler(ISupplierRepository suppliers, IUnitOfWork uow)
    {
        _suppliers = suppliers;
        _uow = uow;
    }

    public async Task<Result<SupplierResponse>> Handle(CreateSupplierCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;
        var created = Domain.Supplier.Create(request.Code, request.Name, request.Gstin,
            request.ContactJson, request.PaymentTerms);
        if (created.IsFailure)
        {
            return Result<SupplierResponse>.Failure(created.Error!);
        }

        if (await _suppliers.ExistsAsync(s => s.Code == request.Code, ct))
        {
            return Result<SupplierResponse>.Failure(Errors.Conflict($"Supplier code '{request.Code}' already exists."));
        }

        var supplier = created.Value!;
        _suppliers.Add(supplier);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<SupplierResponse>.Failure(Errors.Conflict($"Supplier code '{request.Code}' already exists."));
        }

        return Result<SupplierResponse>.Success(SupplierResponse.From(supplier));
    }
}
