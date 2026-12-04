using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.Receivables;

/// <summary>
/// Records an amount owed by a B2B customer, against an Orders order.
/// B2bCustomerId and OrderId are plain uuids — never validated against
/// Orders' tables from here. This is where the B2B credit reserve from
/// Orders settles: the invoice settlement against the reserve lands here
/// as a receivable, and payments against it close it out. Emits
/// <c>ReceivableCreated</c>. No idempotency key on receivables (the DDL
/// has none).
/// </summary>
public sealed record CreateReceivableCommand(CreateReceivableRequest Request)
    : ICommand<ReceivableResponse>;

public sealed class CreateReceivableCommandValidator
    : AbstractValidator<CreateReceivableCommand>
{
    public CreateReceivableCommandValidator()
    {
        RuleFor(x => x.Request.B2bCustomerId).NotEmpty()
            .When(x => x.Request.B2bCustomerId.HasValue);
        RuleFor(x => x.Request.OrderId).NotEmpty()
            .When(x => x.Request.OrderId.HasValue);
        RuleFor(x => x.Request.Amount).GreaterThan(0);
        RuleFor(x => x.Request.DueDate).NotEqual(default(DateOnly));
    }
}

public sealed class CreateReceivableCommandHandler
    : IRequestHandler<CreateReceivableCommand, Result<ReceivableResponse>>
{
    private readonly IReceivableRepository _receivables;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateReceivableCommandHandler(IReceivableRepository receivables,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _receivables = receivables;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReceivableResponse>> Handle(CreateReceivableCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.Receivable.Create(request.B2bCustomerId, request.OrderId,
            request.Amount, request.DueDate);
        if (created.IsFailure)
        {
            return Result<ReceivableResponse>.Failure(created.Error!);
        }

        var receivable = created.Value!;
        _receivables.Add(receivable);

        await _outbox.AddAsync("Receivable", receivable.Id, nameof(ReceivableCreated),
            new ReceivableCreated(_tenant.TenantId, receivable.Id,
                receivable.B2bCustomerId, receivable.OrderId, receivable.Amount,
                receivable.DueDate, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReceivableResponse>.Success(ReceivableResponse.From(receivable));
    }
}
