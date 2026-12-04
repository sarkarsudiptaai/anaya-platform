using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.EWayBills;

/// <summary>
/// Marks an ACTIVE e-way bill expired (ACTIVE → EXPIRED). A recorded
/// decision by the operator — the validity window is the operator's data,
/// and no background expiry worker exists in this layer. Emits
/// <c>EWayBillExpired</c>.
/// </summary>
public sealed record MarkExpiredEWayBillCommand(Guid EWayBillId)
    : ICommand<EWayBillResponse>;

public sealed class MarkExpiredEWayBillCommandValidator
    : AbstractValidator<MarkExpiredEWayBillCommand>
{
    public MarkExpiredEWayBillCommandValidator()
    {
        RuleFor(x => x.EWayBillId).NotEmpty();
    }
}

public sealed class MarkExpiredEWayBillCommandHandler
    : IRequestHandler<MarkExpiredEWayBillCommand, Result<EWayBillResponse>>
{
    private readonly IEWayBillRepository _bills;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkExpiredEWayBillCommandHandler(IEWayBillRepository bills, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _bills = bills;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<EWayBillResponse>> Handle(MarkExpiredEWayBillCommand cmd,
        CancellationToken ct)
    {
        var bill = await _bills.GetByIdAsync(cmd.EWayBillId, ct);
        if (bill is null)
        {
            return Result<EWayBillResponse>.Failure(Errors.NotFound("EWayBill"));
        }

        var expired = bill.MarkExpired();
        if (expired.IsFailure)
        {
            return Result<EWayBillResponse>.Failure(expired.Error!);
        }

        await _outbox.AddAsync("EWayBill", bill.Id, nameof(EWayBillExpired),
            new EWayBillExpired(_tenant.TenantId, bill.Id, bill.DocumentType,
                bill.DocumentId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<EWayBillResponse>.Success(EWayBillResponse.From(bill));
    }
}
