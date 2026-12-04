using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Application.Consumers;

/// <summary>
/// Consumer of the three loyalty-points events: feeds the loyalty core.
/// K44 records pointsEarned / pointsRedeemed / pointsAdjusted per month
/// (RECORDED — the liability value stays null: Σ outstanding points ×
/// value per point, and the value per point is a policy input, not in
/// the events). A negative adjustment is recorded as a signed delta;
/// whether it is an expiry cannot be told from the event (Customer's
/// convention is that expiry is an ADJUST with a negative delta, but a
/// manual correction is the same shape), so no separate expiry component
/// is invented. K43 records activeMembers — distinct customers with
/// earn/redeem/adjust activity in the month, via the row's SeenKeys, so
/// a redelivery never double-counts a member; the enrolment/active %
/// stays null (total members come from LoyaltyAccountCreated, which no
/// first-build consumer reads). The events carry no store and no tier,
/// so the dimensions are the programme month only. Idempotent via
/// inbox_events: the event id is account + balance + timestamp (the
/// events carry no transaction id — a redelivery carries the same
/// balance and timestamp and is a no-op; two distinct movements on one
/// account with the same balance in the same tick would collide, a
/// documented limit).
/// </summary>
public sealed class LoyaltyPointsHandler
{
    private readonly IInboxStore _inbox;
    private readonly KpiValueUpdater _updater;
    private readonly IUnitOfWork _uow;

    public LoyaltyPointsHandler(IInboxStore inbox, KpiValueUpdater updater, IUnitOfWork uow)
    {
        _inbox = inbox;
        _updater = updater;
        _uow = uow;
    }

    public Task<Result> HandleAsync(LoyaltyPointsEarned evt, CancellationToken ct = default) =>
        HandlePointsAsync(evt.TenantId, evt.LoyaltyAccountId, evt.CustomerId, "K44",
            new Dictionary<string, decimal> { ["pointsEarned"] = evt.Points },
            $"LoyaltyPointsEarned:{evt.LoyaltyAccountId}:{evt.Balance}:{evt.OccurredAt:O}",
            evt.OccurredAt, ct);

    public Task<Result> HandleAsync(LoyaltyPointsRedeemed evt, CancellationToken ct = default) =>
        HandlePointsAsync(evt.TenantId, evt.LoyaltyAccountId, evt.CustomerId, "K44",
            new Dictionary<string, decimal> { ["pointsRedeemed"] = evt.Points },
            $"LoyaltyPointsRedeemed:{evt.LoyaltyAccountId}:{evt.Balance}:{evt.OccurredAt:O}",
            evt.OccurredAt, ct);

    public Task<Result> HandleAsync(LoyaltyPointsAdjusted evt, CancellationToken ct = default) =>
        HandlePointsAsync(evt.TenantId, evt.LoyaltyAccountId, evt.CustomerId, "K44",
            new Dictionary<string, decimal> { ["pointsAdjusted"] = evt.PointsDelta },
            $"LoyaltyPointsAdjusted:{evt.LoyaltyAccountId}:{evt.Balance}:{evt.OccurredAt:O}",
            evt.OccurredAt, ct);

    private async Task<Result> HandlePointsAsync(Guid tenantId, Guid accountId, Guid customerId,
        string kpiId, IReadOnlyDictionary<string, decimal> components, string eventId,
        DateTimeOffset occurredAt, CancellationToken ct)
    {
        if (!await _inbox.TryRecordAsync(eventId, tenantId, ct))
        {
            return Result.Success(); // redelivery: already processed
        }

        var month = PeriodKeys.Month(occurredAt);

        var points = await _updater.AddDeltaAsync(tenantId, kpiId, month,
            KpiDimensions.Empty, components, eventId, ct, KpiValue.Recorded);
        if (points.IsFailure)
        {
            return Result.Failure(points.Error!);
        }

        var seen = await _updater.EnsureSeenAsync(tenantId, "K43", month,
            KpiDimensions.Empty, customerId.ToString(), eventId, ct);
        if (seen.IsFailure)
        {
            return Result.Failure(seen.Error!);
        }

        if (seen.Value)
        {
            var active = await _updater.AddDeltaAsync(tenantId, "K43", month,
                KpiDimensions.Empty,
                new Dictionary<string, decimal> { ["activeMembers"] = 1m },
                eventId, ct, KpiValue.Recorded);
            if (active.IsFailure)
            {
                return Result.Failure(active.Error!);
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
