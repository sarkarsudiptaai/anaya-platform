using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.ItcClaims;

/// <summary>
/// Claims input tax credit against a supplier invoice. The cap rule: the
/// cumulative CLAIMED amount for the invoice (existing claims + this one)
/// must not exceed what the GST ledger states for that document (the sum
/// of <c>itc_claimed</c> across its ledger entries) — otherwise 400. A
/// reversed claim frees its amount. Known limit (documented, same class
/// as Finance's payment-cap race): read-then-write, so two concurrent
/// claims could both pass the cap; the DDL carries no guard. Emits
/// <c>ItcClaimed</c>.
/// </summary>
public sealed record CreateItcClaimCommand(CreateItcClaimRequest Request)
    : ICommand<ItcClaimResponse>;

public sealed class CreateItcClaimCommandValidator : AbstractValidator<CreateItcClaimCommand>
{
    public CreateItcClaimCommandValidator()
    {
        RuleFor(x => x.Request.SupplierInvoiceId).NotEmpty();
        RuleFor(x => x.Request.ItcAmount).GreaterThan(0);
    }
}

public sealed class CreateItcClaimCommandHandler
    : IRequestHandler<CreateItcClaimCommand, Result<ItcClaimResponse>>
{
    private readonly IItcClaimRepository _claims;
    private readonly IGstLedgerEntryRepository _ledger;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateItcClaimCommandHandler(IItcClaimRepository claims,
        IGstLedgerEntryRepository ledger, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _claims = claims;
        _ledger = ledger;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ItcClaimResponse>> Handle(CreateItcClaimCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var alreadyClaimed = await _claims.GetTotalClaimedAsync(
            request.SupplierInvoiceId, ct);
        var ledgerStates = await _ledger.GetTotalItcClaimedAsync(
            request.SupplierInvoiceId, ct);
        if (alreadyClaimed + request.ItcAmount > ledgerStates)
        {
            return Result<ItcClaimResponse>.Failure(Errors.Validation(
                $"ITC claim of {request.ItcAmount} exceeds what the GST ledger " +
                $"states for this invoice ({ledgerStates} claimable, " +
                $"{alreadyClaimed} already claimed)."));
        }

        var created = Domain.ItcClaim.Create(request.SupplierInvoiceId,
            request.ItcAmount);
        if (created.IsFailure)
        {
            return Result<ItcClaimResponse>.Failure(created.Error!);
        }

        var claim = created.Value!;
        _claims.Add(claim);

        await _outbox.AddAsync("ItcClaim", claim.Id, nameof(ItcClaimed),
            new ItcClaimed(_tenant.TenantId, claim.Id, claim.SupplierInvoiceId,
                claim.ItcAmount, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ItcClaimResponse>.Success(ItcClaimResponse.From(claim));
    }
}
