using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.EWayBills;

/// <summary>
/// Cancels an ACTIVE e-way bill (ACTIVE → CANCELLED). A cancelled bill
/// stays cancelled; it is never edited or deleted. Emits
/// <c>EWayBillCancelled</c>.
/// </summary>
public sealed record CancelEWayBillCommand(Guid EWayBillId)
    : ICommand<EWayBillResponse>;

public sealed class CancelEWayBillCommandValidator : AbstractValidator<CancelEWayBillCommand>
{
    public CancelEWayBillCommandValidator()
    {
        RuleFor(x => x.EWayBillId).NotEmpty();
    }
}

public sealed class CancelEWayBillCommandHandler
    : IRequestHandler<CancelEWayBillCommand, Result<EWayBillResponse>>
{
    private readonly IEWayBillRepository _bills;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CancelEWayBillCommandHandler(IEWayBillRepository bills, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _bills = bills;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<EWayBillResponse>> Handle(CancelEWayBillCommand cmd,
        CancellationToken ct)
    {
        var bill = await _bills.GetByIdAsync(cmd.EWayBillId, ct);
        if (bill is null)
        {
            return Result<EWayBillResponse>.Failure(Errors.NotFound("EWayBill"));
        }

        var cancelled = bill.Cancel();
        if (cancelled.IsFailure)
        {
            return Result<EWayBillResponse>.Failure(cancelled.Error!);
        }

        await _outbox.AddAsync("EWayBill", bill.Id, nameof(EWayBillCancelled),
            new EWayBillCancelled(_tenant.TenantId, bill.Id, bill.DocumentType,
                bill.DocumentId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<EWayBillResponse>.Success(EWayBillResponse.From(bill));
    }
}
