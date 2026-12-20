using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Returns.Application.Commands.Returns;

/// <summary>
/// Creates a RECEIVED return with its lines in one call. A return is a
/// receipt document, not a draft being built up — the goods are physically in
/// the store when the document is created, so the lines are known at receipt
/// (this is a deliberate deviation from the Orders/POS pattern of creating
/// the document empty and adding lines afterwards; AddReturnLine still exists
/// for corrections while the return is RECEIVED). ReturnNumber and
/// IdempotencyKey are both unique — a duplicate returns 409, and a repeated
/// idempotency key returns the original return instead of creating a second
/// one. SourceId is a cross-service reference (pos.sales or orders.orders)
/// and is not validated against the other service's database. The receiving
/// store is required (integration pass §7.2 option (a), adopted 2026-12-19):
/// a missing or empty StoreId is refused, because the goods are physically
/// in exactly one store and Inventory posts them back in and quarantines
/// them there. Each line's ReturnedValue snapshot (from the source
/// sale/order) is stored at receipt and caps later refunds (D-A9). Emits
/// <c>ReturnReceived</c> with the lines, so Inventory can post the goods in
/// and quarantine them (L6) and POS can mark the original sale RETURNED (a
/// later integration step — the sale is returned whatever the outcome).
/// </summary>
public sealed record CreateReturnCommand(CreateReturnRequest Request)
    : ICommand<ReturnResponse>;

public sealed class CreateReturnCommandValidator : AbstractValidator<CreateReturnCommand>
{
    public CreateReturnCommandValidator()
    {
        RuleFor(x => x.Request.ReturnNumber).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.SourceType).Must(s => s is Domain.Return.SourcePosSale
                or Domain.Return.SourceOrder)
            .WithMessage("SourceType must be POS_SALE or ORDER.");
        RuleFor(x => x.Request.SourceId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty()
            .WithMessage("StoreId is required: a return is received into exactly one store.");
        RuleFor(x => x.Request.CustomerId).NotEmpty()
            .When(x => x.Request.CustomerId.HasValue);
        RuleFor(x => x.Request.CustomerPhone).MaximumLength(20)
            .When(x => x.Request.CustomerPhone is not null);
        RuleFor(x => x.Request.ReasonCode).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.ReturnDate).NotEqual(default(DateOnly));
        RuleFor(x => x.Request.IdempotencyKey).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Request.Lines).NotEmpty()
            .WithMessage("A return must have at least one line.");
        RuleForEach(x => x.Request.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.SkuId).NotEmpty();
            line.RuleFor(l => l.QtyReturned).GreaterThan(0);
            line.RuleFor(l => l.Condition).Must(c => c is Domain.ReturnLine.Good
                    or Domain.ReturnLine.Damaged or Domain.ReturnLine.Expired)
                .WithMessage("Condition must be GOOD, DAMAGED or EXPIRED.");
            line.RuleFor(l => l.ReturnedValue).GreaterThanOrEqualTo(0);
        });
    }
}

public sealed class CreateReturnCommandHandler
    : IRequestHandler<CreateReturnCommand, Result<ReturnResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IReturnLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateReturnCommandHandler(IReturnRepository returns, IReturnLineRepository lines,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _returns = returns;
        _lines = lines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReturnResponse>> Handle(CreateReturnCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _returns.ExistsAsync(r => r.ReturnNumber == request.ReturnNumber, ct))
        {
            return Result<ReturnResponse>.Failure(Errors.Conflict(
                $"Return {request.ReturnNumber} already exists."));
        }

        var existing = await _returns.ListAsync(
            r => r.IdempotencyKey == request.IdempotencyKey,
            new PaginationParams(1, 1), ct);
        if (existing.Total > 0)
        {
            return Result<ReturnResponse>.SuccessReplay(ReturnResponse.From(existing.Items[0]));
        }

        var created = Domain.Return.Create(request.ReturnNumber, request.SourceType,
            request.SourceId, request.StoreId, request.CustomerId, request.ReasonCode,
            request.ReturnDate, request.IdempotencyKey, request.CustomerPhone);
        if (created.IsFailure)
        {
            return Result<ReturnResponse>.Failure(created.Error!);
        }

        var ret = created.Value!;
        var lines = new List<Domain.ReturnLine>();
        foreach (var line in request.Lines)
        {
            var createdLine = Domain.ReturnLine.Create(ret.Id, line.SkuId,
                line.QtyReturned, line.Condition, line.ReturnedValue, line.TaxAmount,
                    line.CgstAmount, line.SgstAmount, line.IgstAmount, line.CessAmount);
            if (createdLine.IsFailure)
            {
                return Result<ReturnResponse>.Failure(createdLine.Error!);
            }

            lines.Add(createdLine.Value!);
        }

        _returns.Add(ret);
        foreach (var line in lines)
        {
            _lines.Add(line);
        }

        await _outbox.AddAsync("Return", ret.Id, nameof(ReturnReceived),
            new ReturnReceived(_tenant.TenantId, ret.Id, ret.ReturnNumber, ret.SourceType,
                ret.SourceId, ret.StoreId!.Value, ReturnHelpers.ToLineItems(lines),
                DateTimeOffset.UtcNow, ret.CustomerId, ret.CustomerPhone), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<ReturnResponse>.Failure(Errors.Conflict(
                $"Return {request.ReturnNumber} already exists."));
        }

        return Result<ReturnResponse>.Success(ReturnResponse.From(ret));
    }
}
