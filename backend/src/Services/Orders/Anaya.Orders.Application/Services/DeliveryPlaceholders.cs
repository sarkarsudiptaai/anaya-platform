namespace Anaya.Orders.Application.Services;

// Slice 9 external seams — PLACEHOLDERS ONLY (standing rule): logistics /
// courier, customer notification and payment providers are interfaces +
// config. No vendor is named, no live call is made. A provider is wired
// only after Babi freezes one (Integration dispatcher, Slice 14).

/// <summary>Customer notification seam (SMS/WhatsApp/email). Config-gated.</summary>
public interface INotificationGateway
{
    bool IsConfigured { get; }
    Task SendAsync(string channel, string templateCode, string recipient,
        CancellationToken ct = default);
}

/// <summary>Log-only placeholder: records intent, sends nothing.</summary>
/// <summary>Config for placeholder seams, bound from appsettings in the Api host.</summary>
public sealed class DeliveryOptions
{
    public string? NotificationProvider { get; set; }
    public string? LogisticsProvider { get; set; }
    public bool InterStateTax { get; set; }
    public string? PlaceOfSupply { get; set; }
}

public sealed class PlaceholderNotificationGateway : INotificationGateway
{
    private readonly DeliveryOptions _options;
    public PlaceholderNotificationGateway(DeliveryOptions? options = null)
        => _options = options ?? new DeliveryOptions();

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.NotificationProvider);

    public Task SendAsync(string channel, string templateCode, string recipient,
        CancellationToken ct = default)
    {
        // Intentionally no-op until a provider is frozen and configured.
        return Task.CompletedTask;
    }
}

/// <summary>Courier booking/AWB seam. Config-gated; AWB stays null until configured.</summary>
public interface ICourierGateway
{
    bool IsConfigured { get; }
    Task<string?> BookAsync(string carrierCode, Guid fulfilmentId,
        CancellationToken ct = default);
}

public sealed class PlaceholderCourierGateway : ICourierGateway
{
    private readonly DeliveryOptions _options;
    public PlaceholderCourierGateway(DeliveryOptions? options = null)
        => _options = options ?? new DeliveryOptions();

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.LogisticsProvider);

    public Task<string?> BookAsync(string carrierCode, Guid fulfilmentId,
        CancellationToken ct = default) => Task.FromResult<string?>(null);
}

/// <summary>Helper: queue a notification intent row for an order status change.</summary>
public static class NotificationIntents
{
    public static Domain.NotificationLog ForOrder(Domain.Order order, string templateCode,
        INotificationGateway gateway)
    {
        var recipient = order.DeliveryPhone ?? string.Empty;
        return Domain.NotificationLog.Create(order.Id, "SMS", templateCode,
            recipient, gateway.IsConfigured && recipient.Length > 0);
    }
}
