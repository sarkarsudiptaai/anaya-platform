using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// One till day: a till is opened with counted cash, sales are rung against
/// it, and it is closed with counted cash against an expected figure. One
/// open/close cycle per till per day (Process E, day-end G). Status is OPEN
/// or CLOSED; only an OPEN session can be closed. ExpectedCash is computed
/// by the close handler from the session's COMPLETED sales (opening cash +
/// cash taken, capped per sale at its grand total — overpayment beyond the
/// total is change given back, not cash held); Variance is ClosingCash minus
/// ExpectedCash, so a short till shows negative.
/// </summary>
public sealed class DaySession : IAuditable
{
    public const string Open = "OPEN";
    public const string Closed = "CLOSED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    /// <summary>References identity.stores; no FK across services.</summary>
    public Guid StoreId { get; private set; }
    /// <summary>References master.tills; no FK across services.</summary>
    public Guid TillId { get; private set; }
    public Guid OpenedBy { get; private set; }
    /// <summary>Trading date in the store timezone/cut-off (S-E5.1), set by
    /// the server at open — never client-supplied.</summary>
    public DateOnly BusinessDate { get; private set; }
    public Guid? ClosedBy { get; private set; }
    public string? CloseOverrideReason { get; private set; }
    public Guid? CloseApprovedBy { get; private set; }
    /// <summary>Set when this session is a supervised re-open of a closed
    /// session for the same till + business date (S-E5.1).</summary>
    public Guid? ReopenOfSessionId { get; private set; }
    public string? ReopenReason { get; private set; }
    public Guid? ReopenApprovedBy { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }
    public decimal OpeningCash { get; private set; }
    public string Status { get; private set; } = Open;
    public DateTimeOffset? ClosedAt { get; private set; }
    public decimal? ClosingCash { get; private set; }
    public decimal? ExpectedCash { get; private set; }
    public decimal? Variance { get; private set; }
    // Slice 6 blind close (S-E5.6/S-E5.7): denomination count as declared,
    // variance governance, sequential Z identity.
    public string? DenominationCount { get; private set; }
    public string? VarianceReason { get; private set; }
    public Guid? VarianceApprovedBy { get; private set; }
    public long? ZNumber { get; private set; }
    public int ZPrintCount { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private DaySession()
    {
    }

    private DaySession(Guid storeId, Guid tillId, Guid openedBy, decimal openingCash,
        DateOnly businessDate)
    {
        Id = Guid.NewGuid();
        StoreId = storeId;
        TillId = tillId;
        OpenedBy = openedBy;
        BusinessDate = businessDate;
        OpenedAt = DateTimeOffset.UtcNow;
        OpeningCash = openingCash;
    }

    public static Result<DaySession> Create(Guid storeId, Guid tillId, Guid openedBy,
        decimal openingCash, DateOnly? businessDate = null)
    {
        if (storeId == Guid.Empty)
        {
            return Result<DaySession>.Failure(Errors.Validation("StoreId is required."));
        }

        if (tillId == Guid.Empty)
        {
            return Result<DaySession>.Failure(Errors.Validation("TillId is required."));
        }

        if (openedBy == Guid.Empty)
        {
            return Result<DaySession>.Failure(Errors.Validation("OpenedBy is required."));
        }

        if (openingCash < 0)
        {
            return Result<DaySession>.Failure(Errors.Validation(
                "OpeningCash cannot be negative."));
        }

        return Result<DaySession>.Success(new DaySession(storeId, tillId, openedBy, openingCash,
            businessDate ?? DateOnly.FromDateTime(DateTime.UtcNow)));
    }

    /// <summary>
    /// Closes an OPEN session with counted cash. ExpectedCash is supplied by
    /// the caller (the close handler computes it from the day's sales);
    /// Variance is ClosingCash minus ExpectedCash.
    /// </summary>
    public void MarkReopenOf(Guid closedSessionId, string reason, Guid approvedBy)
    {
        ReopenOfSessionId = closedSessionId;
        ReopenReason = reason.Trim();
        ReopenApprovedBy = approvedBy;
    }

    public Result Close(decimal closingCash, decimal expectedCash, Guid? closedBy = null,
        string? overrideReason = null, Guid? overrideApprovedBy = null)
    {
        if (Status != Open)
        {
            return Result.Failure(Errors.Validation(
                $"Only an OPEN day session can be closed (current status: {Status})."));
        }

        if (closingCash < 0)
        {
            return Result.Failure(Errors.Validation("ClosingCash cannot be negative."));
        }

        // ExpectedCash may go negative only through recorded payouts
        // exceeding takings — that is exactly what blind close must show.

        ClosedBy = closedBy;
        CloseOverrideReason = string.IsNullOrWhiteSpace(overrideReason) ? null : overrideReason.Trim();
        CloseApprovedBy = overrideApprovedBy;
        ClosingCash = closingCash;
        ExpectedCash = expectedCash;
        Variance = closingCash - expectedCash;
        ClosedAt = DateTimeOffset.UtcNow;
        Status = Closed;
        return Result.Success();
    }

    public void StampBlindClose(string? denominationCount, string? varianceReason,
        Guid? varianceApprovedBy, long? zNumber)
    {
        DenominationCount = string.IsNullOrWhiteSpace(denominationCount)
            ? null : denominationCount;
        VarianceReason = string.IsNullOrWhiteSpace(varianceReason)
            ? null : varianceReason.Trim();
        VarianceApprovedBy = varianceApprovedBy;
        ZNumber = zNumber;
    }

    public int RecordZPrint() => ++ZPrintCount;
}
