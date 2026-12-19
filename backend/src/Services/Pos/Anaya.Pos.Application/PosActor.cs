using Anaya.Shared.Kernel;

namespace Anaya.Pos.Application;

/// <summary>
/// Who is acting, built by the Api layer from JWT claims only (sub, perm,
/// store_id) — never from a request body (Slice 3, S-E2.1/S-E2.11). An
/// approver is a second PosActor built from the approver's own access token
/// presented in the X-Approver-Authorization header (manager step-up): the
/// approver authenticates, they are not named by a pasted GUID.
/// Store scope: a user may act only in stores named by their store_id
/// claims (Identity UserStore assignments), unless they hold
/// pos.store.unrestricted (Owner/Store Manager seed). No assignments and
/// no unrestricted permission = no store access (fail closed).
/// </summary>
public sealed record PosActor(
    Guid UserId,
    IReadOnlySet<string> Permissions,
    IReadOnlySet<Guid> StoreIds)
{
    public const string StoreUnrestricted = "pos.store.unrestricted";

    public bool Has(string permission) =>
        Permissions.Contains(permission)
        // Legacy pos.write implies only the non-sensitive till actions, so a
        // pre-Slice-3 token can still sell/open but cannot void, close or
        // resolve conflicts (S-E2.2 exit check). Re-login mints granular codes.
        || (Permissions.Contains("pos.write")
            && permission is "pos.sell" or "pos.day.open" or "pos.sync.write");

    public bool CanAccessStore(Guid storeId) =>
        Permissions.Contains(StoreUnrestricted) || StoreIds.Contains(storeId);

    public Result RequireStore(Guid storeId) => CanAccessStore(storeId)
        ? Result.Success()
        : Result.Failure(Errors.Forbidden(
            "You are not assigned to this store. Ask an administrator to assign it."));

    public static PosActor Unrestricted(Guid userId, params string[] permissions) =>
        new(userId,
            new HashSet<string>(permissions) { StoreUnrestricted },
            new HashSet<Guid>());

    public static Result<PosActor> Require(PosActor? actor) =>
        actor is not null && actor.UserId != Guid.Empty
            ? Result<PosActor>.Success(actor)
            : Result<PosActor>.Failure(Errors.Unauthorized(
                "The authenticated user has no usable id claim."));

    /// <summary>Validates a step-up approver: present, a different person,
    /// holding the approval permission, and scoped to the store.</summary>
    public static Result<PosActor> RequireApprover(PosActor actor, PosActor? approver,
        string permission, Guid storeId)
    {
        if (approver is null || approver.UserId == Guid.Empty)
        {
            return Result<PosActor>.Failure(Errors.Unauthorized(
                "A manager must approve this with their own sign-in (approver token missing)."));
        }

        if (approver.UserId == actor.UserId)
        {
            return Result<PosActor>.Failure(Errors.Validation(
                "The approver must be a different person from the actor."));
        }

        if (!approver.Has(permission))
        {
            return Result<PosActor>.Failure(Errors.Forbidden(
                $"The approver does not hold the {permission} permission."));
        }

        var scope = approver.RequireStore(storeId);
        return scope.IsFailure
            ? Result<PosActor>.Failure(scope.Error!)
            : Result<PosActor>.Success(approver);
    }
}

/// <summary>Business-day settings (S-E5.1): store timezone + trading cut-off.
/// Config Pos:BusinessTimeZone / Pos:BusinessDayCutoff; defaults are the
/// established demo locale (Asia/Kolkata, midnight) and are reversible config,
/// not invented vendor behaviour.</summary>
public sealed record BusinessDayOptions(string TimeZoneId = "Asia/Kolkata",
    string Cutoff = "00:00")
{
    public DateOnly BusinessDate(DateTimeOffset utcNow)
    {
        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            tz = TimeZoneInfo.Utc;
        }

        var local = TimeZoneInfo.ConvertTime(utcNow, tz);
        var cutoff = TimeOnly.TryParse(Cutoff, out var parsed) ? parsed : TimeOnly.MinValue;
        var date = DateOnly.FromDateTime(local.DateTime);
        return TimeOnly.FromDateTime(local.DateTime) < cutoff ? date.AddDays(-1) : date;
    }
}
