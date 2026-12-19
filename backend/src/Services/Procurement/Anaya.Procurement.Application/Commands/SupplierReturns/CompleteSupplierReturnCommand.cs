using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.SupplierReturns;

/// <summary>
/// Completes an APPROVED return — the goods have left. Outbox
/// <c>ProcurementSupplierReturnCompleted</c> carries the SKU, quantity and
/// the store copied from the GRN at create (integration pass §8 L11) so
/// Inventory posts the stock out of that store. A legacy return with no
/// store (created before the column, not backfilled) is refused rather
/// than emitting an empty store Inventory would have to guess at.
/// </summary>
public sealed record CompleteSupplierReturnCommand(Guid SupplierReturnId) : ICommand<SupplierReturnResponse>;

public sealed class CompleteSupplierReturnCommandValidator : AbstractValidator<CompleteSupplierReturnCommand>
{
    public CompleteSupplierReturnCommandValidator()
    {
        RuleFor(x => x.SupplierReturnId).NotEmpty();
    }
}

public sealed class CompleteSupplierReturnCommandHandler : IRequestHandler<CompleteSupplierReturnCommand, Result<SupplierReturnResponse>>
{
    private readonly ISupplierReturnRepository _returns;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CompleteSupplierReturnCommandHandler(ISupplierReturnRepository returns,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _returns = returns;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<SupplierReturnResponse>> Handle(CompleteSupplierReturnCommand cmd, CancellationToken ct)
    {
        var supplierReturn = await _returns.GetByIdAsync(cmd.SupplierReturnId, ct);
        if (supplierReturn is null)
        {
            return Result<SupplierReturnResponse>.Failure(Errors.NotFound($"Supplier return {cmd.SupplierReturnId} was not found."));
        }

        if (supplierReturn.StoreId == Guid.Empty)
        {
            return Result<SupplierReturnResponse>.Failure(Errors.Validation(
                "This supplier return carries no StoreId (created before the store " +
                "was copied from the GRN); backfill supplier_returns.store_id from " +
                "the GRN before completing it."));
        }

        var completed = supplierReturn.Complete();
        if (completed.IsFailure)
        {
            return Result<SupplierReturnResponse>.Failure(completed.Error!);
        }

        await _outbox.AddAsync("SupplierReturn", supplierReturn.Id, nameof(ProcurementSupplierReturnCompleted),
            new ProcurementSupplierReturnCompleted(_tenant.TenantId, supplierReturn.Id,
                supplierReturn.GrnId, supplierReturn.StoreId, supplierReturn.SkuId,
                supplierReturn.Qty, DateTimeOffset.UtcNow), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<SupplierReturnResponse>.Success(SupplierReturnResponse.From(supplierReturn));
    }
}
