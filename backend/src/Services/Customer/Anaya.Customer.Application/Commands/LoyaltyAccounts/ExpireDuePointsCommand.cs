using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Application.Services;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Customer.Application.Commands.LoyaltyAccounts;

/// <summary>
/// Scheduled points expiry (S-E13.2): expires every open lot past its
/// expiry in the caller's tenant scope, then emits the liability feed for
/// Finance. Run by PointsExpiryWorker per tenant and manually from the API
/// for the exit check.
/// </summary>
public sealed record ExpireDuePointsCommand : ICommand<ExpireDuePointsResponse>;

public sealed class ExpireDuePointsCommandHandler
    : IRequestHandler<ExpireDuePointsCommand, Result<ExpireDuePointsResponse>>
{
    private readonly LoyaltyPostingService _posting;
    private readonly IUnitOfWork _uow;

    public ExpireDuePointsCommandHandler(LoyaltyPostingService posting, IUnitOfWork uow)
    {
        _posting = posting;
        _uow = uow;
    }

    public async Task<Result<ExpireDuePointsResponse>> Handle(
        ExpireDuePointsCommand cmd, CancellationToken ct)
    {
        var result = await _posting.ExpireDueAsync(DateTimeOffset.UtcNow, ct);
        await _posting.ReportLiabilityAsync(ct);
        await _uow.SaveChangesAsync(ct);
        return Result<ExpireDuePointsResponse>.Success(result);
    }
}

/// <summary>On-demand liability snapshot: emits LoyaltyLiabilityReported
/// for Finance (Slice 12) and returns the figures.</summary>
public sealed record ReportLoyaltyLiabilityCommand : ICommand<LoyaltyLiabilityResponse>;

public sealed class ReportLoyaltyLiabilityCommandHandler
    : IRequestHandler<ReportLoyaltyLiabilityCommand, Result<LoyaltyLiabilityResponse>>
{
    private readonly LoyaltyPostingService _posting;
    private readonly IUnitOfWork _uow;

    public ReportLoyaltyLiabilityCommandHandler(LoyaltyPostingService posting,
        IUnitOfWork uow)
    {
        _posting = posting;
        _uow = uow;
    }

    public async Task<Result<LoyaltyLiabilityResponse>> Handle(
        ReportLoyaltyLiabilityCommand cmd, CancellationToken ct)
    {
        var liability = await _posting.ReportLiabilityAsync(ct);
        await _uow.SaveChangesAsync(ct);
        return Result<LoyaltyLiabilityResponse>.Success(liability);
    }
}
