using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.ItcClaims;

/// <summary>
/// Reverses a CLAIMED ITC claim (CLAIMED → REVERSED). A reversed claim
/// frees its amount for a fresh claim. Emits <c>ItcClaimReversed</c>.
/// </summary>
public sealed record ReverseItcClaimCommand(Guid ItcClaimId)
    : ICommand<ItcClaimResponse>;

public sealed class ReverseItcClaimCommandValidator : AbstractValidator<ReverseItcClaimCommand>
{
    public ReverseItcClaimCommandValidator()
    {
        RuleFor(x => x.ItcClaimId).NotEmpty();
    }
}

public sealed class ReverseItcClaimCommandHandler
    : IRequestHandler<ReverseItcClaimCommand, Result<ItcClaimResponse>>
{
    private readonly IItcClaimRepository _claims;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ReverseItcClaimCommandHandler(IItcClaimRepository claims, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _claims = claims;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ItcClaimResponse>> Handle(ReverseItcClaimCommand cmd,
        CancellationToken ct)
    {
        var claim = await _claims.GetByIdAsync(cmd.ItcClaimId, ct);
        if (claim is null)
        {
            return Result<ItcClaimResponse>.Failure(Errors.NotFound("ItcClaim"));
        }

        var reversed = claim.Reverse();
        if (reversed.IsFailure)
        {
            return Result<ItcClaimResponse>.Failure(reversed.Error!);
        }

        await _outbox.AddAsync("ItcClaim", claim.Id, nameof(ItcClaimReversed),
            new ItcClaimReversed(_tenant.TenantId, claim.Id,
                claim.SupplierInvoiceId, claim.ItcAmount, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ItcClaimResponse>.Success(ItcClaimResponse.From(claim));
    }
}
