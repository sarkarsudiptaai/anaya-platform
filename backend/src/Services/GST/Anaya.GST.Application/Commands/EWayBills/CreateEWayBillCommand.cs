using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.GST.Application.Commands.EWayBills;

/// <summary>
/// Records an e-way bill for a goods-movement document. The e-way bill
/// number, when given, is unique per tenant — a duplicate returns 409.
/// This records the document; it does not call any government portal
/// (external integration, placeholders only). Emits
/// <c>EWayBillGenerated</c>.
/// </summary>
public sealed record CreateEWayBillCommand(CreateEWayBillRequest Request)
    : ICommand<EWayBillResponse>;

public sealed class CreateEWayBillCommandValidator : AbstractValidator<CreateEWayBillCommand>
{
    public CreateEWayBillCommandValidator()
    {
        RuleFor(x => x.Request.DocumentType).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.DocumentId).NotEmpty();
        RuleFor(x => x.Request.EwbNumber).MaximumLength(64);
    }
}

public sealed class CreateEWayBillCommandHandler
    : IRequestHandler<CreateEWayBillCommand, Result<EWayBillResponse>>
{
    private readonly IEWayBillRepository _bills;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateEWayBillCommandHandler(IEWayBillRepository bills, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _bills = bills;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<EWayBillResponse>> Handle(CreateEWayBillCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (request.EwbNumber is not null
            && await _bills.ExistsAsync(b => b.EwbNumber == request.EwbNumber, ct))
        {
            return Result<EWayBillResponse>.Failure(Errors.Conflict(
                $"E-way bill {request.EwbNumber} already exists."));
        }

        var created = Domain.EWayBill.Create(request.DocumentType, request.DocumentId,
            request.EwbNumber, request.ValidFrom, request.ValidTo);
        if (created.IsFailure)
        {
            return Result<EWayBillResponse>.Failure(created.Error!);
        }

        var bill = created.Value!;
        _bills.Add(bill);

        await _outbox.AddAsync("EWayBill", bill.Id, nameof(EWayBillGenerated),
            new EWayBillGenerated(_tenant.TenantId, bill.Id, bill.DocumentType,
                bill.DocumentId, bill.EwbNumber, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<EWayBillResponse>.Failure(Errors.Conflict(
                $"E-way bill {request.EwbNumber} already exists."));
        }

        return Result<EWayBillResponse>.Success(EWayBillResponse.From(bill));
    }
}
