using Anaya.Shared.Kernel;

namespace Anaya.Integration.Domain;

/// <summary>
/// An outbound webhook subscription: when this platform raises an event
/// of the given type, the registered target URL is called for the owning
/// external system. This service only REGISTERS the subscription — the
/// actual HTTP dispatch is a swappable interface
/// (<c>IWebhookDispatcher</c>, log-only default, placeholder) and no live
/// call is made here. The event type is a string the publisher supplies;
/// the target URL must be a valid absolute http(s) URL. A webhook is
/// deleted only while no delivery has ever been recorded against it (the
/// handler guards that, 409 otherwise) — deliveries are history.
/// </summary>
public sealed class Webhook : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid ExternalSystemId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public string TargetUrl { get; private set; } = string.Empty;
    public string Status { get; private set; } = Active;
    /// <summary>Slice 14 S-E15.4: payload contract version stamped on deliveries.</summary>
    public int PayloadVersion { get; private set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Webhook()
    {
    }

    private Webhook(Guid externalSystemId, string eventType, string targetUrl)
    {
        Id = Guid.NewGuid();
        ExternalSystemId = externalSystemId;
        EventType = eventType;
        TargetUrl = targetUrl;
    }

    public static Result<Webhook> Create(Guid externalSystemId,
        string eventType, string targetUrl)
    {
        if (externalSystemId == Guid.Empty)
        {
            return Result<Webhook>.Failure(Errors.Validation(
                "ExternalSystemId is required."));
        }

        if (string.IsNullOrWhiteSpace(eventType))
        {
            return Result<Webhook>.Failure(Errors.Validation(
                "EventType is required."));
        }

        if (string.IsNullOrWhiteSpace(targetUrl)
            || !ExternalSystem.IsHttpUrl(targetUrl.Trim()))
        {
            return Result<Webhook>.Failure(Errors.Validation(
                "TargetUrl must be a valid absolute http(s) URL."));
        }

        return Result<Webhook>.Success(new Webhook(externalSystemId,
            eventType.Trim(), targetUrl.Trim()));
    }

    /// <summary>Slice 14 S-E15.4: subscription pattern match — exact,
    /// "*" (all), or "Prefix.*" (event family). Tenant scoping is the
    /// query filter's job; this only decides the event-type match.</summary>
    public bool MatchesEvent(string eventType)
    {
        if (Status != Active || string.IsNullOrWhiteSpace(eventType)) return false;
        if (EventType == "*") return true;
        if (EventType.EndsWith(".*", StringComparison.Ordinal))
            return eventType.StartsWith(EventType[..^1], StringComparison.Ordinal);
        return string.Equals(EventType, eventType, StringComparison.Ordinal);
    }

    public Result SetPayloadVersion(int version)
    {
        if (version < 1) return Result.Failure(Errors.Validation("PayloadVersion must be >= 1."));
        PayloadVersion = version;
        return Result.Success();
    }

    /// <summary>Event type and target URL are editable, in either status.</summary>
    public Result Update(string eventType, string targetUrl)
    {
        if (string.IsNullOrWhiteSpace(eventType))
        {
            return Result<Webhook>.Failure(Errors.Validation(
                "EventType is required."));
        }

        if (string.IsNullOrWhiteSpace(targetUrl)
            || !ExternalSystem.IsHttpUrl(targetUrl.Trim()))
        {
            return Result<Webhook>.Failure(Errors.Validation(
                "TargetUrl must be a valid absolute http(s) URL."));
        }

        EventType = eventType.Trim();
        TargetUrl = targetUrl.Trim();
        return Result.Success();
    }

    public Result Activate()
    {
        if (Status != Inactive)
        {
            return Result.Failure(Errors.Validation(
                "Only an INACTIVE webhook can be activated."));
        }

        Status = Active;
        return Result.Success();
    }

    public Result Deactivate()
    {
        if (Status != Active)
        {
            return Result.Failure(Errors.Validation(
                "Only an ACTIVE webhook can be deactivated."));
        }

        Status = Inactive;
        return Result.Success();
    }
}
