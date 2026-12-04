using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Payables;

/// <summary>
/// Records an amount owed to a supplier, against a Procurement invoice.
/// SupplierId and InvoiceId are plain uuids — never validated against
/// Procurement's tables from here. Emits <c>PayableCreated</c>. There is
/// no idempotency key on payables (the DDL has none): the caller dedupes
/// on the invoice, and a second payable for the same invoice is a second
/// payable, not a replay.
/// </summary>
public sealed record CreatePayableCommand(CreatePayableRequest Request)
    : ICommand<PayableResponse>;

public sealed class CreatePayableCommandValidator : AbstractValidator<CreatePayableCommand>
{
    public CreatePayableCommandValidator()
    {
        RuleFor(x => x.Request.SupplierId).NotEmpty();
        RuleFor(x => x.Request.InvoiceId).NotEmpty();
        RuleFor(x => x.Request.Amount).GreaterThan(0);
        RuleFor(x => x.Request.DueDate).NotEqual(default(DateOnly));
    }
}

public sealed class CreatePayableCommandHandler
    : IRequestHandler<CreatePayableCommand, Result<PayableResponse>>
{
    private readonly IPayableRepository _payables;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreatePayableCommandHandler(IPayableRepository payables, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _payables = payables;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<PayableResponse>> Handle(CreatePayableCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.Payable.Create(request.SupplierId, request.InvoiceId,
            request.Amount, request.DueDate);
        if (created.IsFailure)
        {
            return Result<PayableResponse>.Failure(created.Error!);
        }

        var payable = created.Value!;
        _payables.Add(payable);

        await _outbox.AddAsync("Payable", payable.Id, nameof(PayableCreated),
            new PayableCreated(_tenant.TenantId, payable.Id, payable.SupplierId,
                payable.InvoiceId, payable.Amount, payable.DueDate,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<PayableResponse>.Success(PayableResponse.From(payable));
    }
}
