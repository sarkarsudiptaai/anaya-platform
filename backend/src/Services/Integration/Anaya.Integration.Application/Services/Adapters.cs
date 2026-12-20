namespace Anaya.Integration.Application.Services;

/// <summary>
/// Slice 14 (S-E15.2): typed adapter contracts for the 7 external
/// integration points. PLACEHOLDER RULE (Babi, 2026-12-04 + Slice 14
/// direction): interfaces + config only, NO vendor named or invented, no
/// live vendor call. The registered implementations are the
/// NotConfigured* adapters below — every call answers NOT_CONFIGURED with
/// the config keys a future vendor freeze must supply. Deterministic
/// Fake* adapters (Infrastructure) exist for contract tests only and are
/// never registered as the live default.
///
/// E-commerce build-vs-buy is NOT frozen (reversible Slice 14 default):
/// e-commerce/marketplace is a channel integration adapter
/// (IMarketplaceAdapter — order ingestion already exists in Orders,
/// Slice 9); no storefront is built. Babi can reverse this when he
/// freezes build-vs-buy.
/// </summary>
public sealed record AdapterResult<T>(string Status, T? Value, string? Message)
{
    public const string Ok = "OK";
    public const string NotConfigured = "NOT_CONFIGURED";
    public const string Failed = "FAILED";
    public bool IsOk => Status == Ok;
    public static AdapterResult<T> Success(T value) => new(Ok, value, null);
    public static AdapterResult<T> NotConfiguredResult(string point) => new(
        NotConfigured, default,
        $"{point} adapter is not configured: no vendor is frozen for this " +
        "integration point. Configure the external system + secret " +
        "references, then wire a vendor implementation behind this interface.");
    public static AdapterResult<T> Failure(string message) => new(Failed, default, message);
}

/// <summary>Static catalogue of the 7 points (admin UX + health).</summary>
public sealed record AdapterPoint(string Point, string SystemType,
    IReadOnlyList<string> Operations, IReadOnlyList<string> RequiredConfigKeys);

public static class AdapterCatalog
{
    public static readonly IReadOnlyList<AdapterPoint> Points = new[]
    {
        new AdapterPoint("PAYMENT_GATEWAY", "PAYMENT",
            new[] { "authorize", "capture", "refund", "status" },
            new[] { "base.url", "api.key.ref", "webhook.secret.ref" }),
        new AdapterPoint("MARKETPLACE_OMS", "MARKETPLACE",
            new[] { "ingest-orders", "acknowledge-order", "push-inventory", "push-price" },
            new[] { "base.url", "api.key.ref", "channel.code" }),
        new AdapterPoint("LOGISTICS_COURIER", "LOGISTICS",
            new[] { "create-shipment", "track", "cancel-shipment", "schedule-pickup" },
            new[] { "base.url", "api.key.ref", "account.code" }),
        new AdapterPoint("EINVOICE_EWAY", "EINVOICE",
            new[] { "generate-einvoice", "generate-eway", "cancel-einvoice" },
            new[] { "base.url", "api.key.ref", "gstin" }),
        new AdapterPoint("BANK", "BANK",
            new[] { "fetch-statement", "initiate-payout", "balance" },
            new[] { "base.url", "api.key.ref", "account.ref" }),
        new AdapterPoint("SSO_IDENTITY", "SSO",
            new[] { "authorize-url", "exchange-code", "userinfo" },
            new[] { "issuer.url", "client.id", "client.secret.ref" }),
        new AdapterPoint("IMPORT_EXPORT", "IMPORT_EXPORT",
            new[] { "validate-import", "commit-import", "generate-export" },
            new[] { "storage.ref" }),
    };
}

// ---- 1. Payment gateway ----
public sealed record PaymentAuthorizeRequest(string Reference, decimal Amount,
    string Currency, string Method);
public sealed record PaymentReceipt(string Reference, string Status,
    string? ProviderReference, decimal Amount);
public interface IPaymentGatewayAdapter
{
    Task<AdapterResult<PaymentReceipt>> AuthorizeAsync(PaymentAuthorizeRequest r, CancellationToken ct = default);
    Task<AdapterResult<PaymentReceipt>> CaptureAsync(string reference, decimal amount, CancellationToken ct = default);
    Task<AdapterResult<PaymentReceipt>> RefundAsync(string reference, decimal amount, string reason, CancellationToken ct = default);
    Task<AdapterResult<PaymentReceipt>> GetStatusAsync(string reference, CancellationToken ct = default);
}

// ---- 2. Marketplace / OMS (e-commerce channel adapter; no storefront) ----
public sealed record ChannelOrderLine(string ExternalSku, decimal Qty, decimal UnitPrice);
public sealed record ChannelOrder(string ExternalOrderId, string ChannelCode,
    string CustomerPhone, IReadOnlyList<ChannelOrderLine> Lines, decimal GrandTotal);
public interface IMarketplaceAdapter
{
    Task<AdapterResult<IReadOnlyList<ChannelOrder>>> IngestOrdersAsync(string channelCode, CancellationToken ct = default);
    Task<AdapterResult<string>> AcknowledgeOrderAsync(string externalOrderId, string status, CancellationToken ct = default);
    Task<AdapterResult<string>> PushInventoryAsync(string externalSku, decimal availableQty, CancellationToken ct = default);
    Task<AdapterResult<string>> PushPriceAsync(string externalSku, decimal price, CancellationToken ct = default);
}

// ---- 3. Logistics / courier ----
public sealed record ShipmentRequest(string Reference, string Pincode,
    decimal WeightKg, decimal CodAmount);
public sealed record ShipmentReceipt(string Reference, string? Awb,
    string Status, string? TrackingUrl);
public interface ILogisticsAdapter
{
    Task<AdapterResult<ShipmentReceipt>> CreateShipmentAsync(ShipmentRequest r, CancellationToken ct = default);
    Task<AdapterResult<ShipmentReceipt>> TrackAsync(string awb, CancellationToken ct = default);
    Task<AdapterResult<ShipmentReceipt>> CancelShipmentAsync(string awb, CancellationToken ct = default);
    Task<AdapterResult<string>> SchedulePickupAsync(string reference, DateOnly date, CancellationToken ct = default);
}

// ---- 4. E-invoice / e-way ----
public sealed record EInvoiceRequest(string InvoiceNumber, string SellerGstin,
    string? BuyerGstin, decimal TaxableValue, decimal TaxAmount);
public sealed record EInvoiceReceipt(string InvoiceNumber, string? Irn,
    string? EwayBillNumber, string Status);
public interface IEInvoiceAdapter
{
    Task<AdapterResult<EInvoiceReceipt>> GenerateEInvoiceAsync(EInvoiceRequest r, CancellationToken ct = default);
    Task<AdapterResult<EInvoiceReceipt>> GenerateEwayAsync(string invoiceNumber, string vehicleNumber, CancellationToken ct = default);
    Task<AdapterResult<EInvoiceReceipt>> CancelEInvoiceAsync(string irn, string reason, CancellationToken ct = default);
}

// ---- 5. Bank ----
public sealed record BankStatementLine(DateOnly Date, decimal Amount,
    string Reference, string Narration);
public interface IBankAdapter
{
    Task<AdapterResult<IReadOnlyList<BankStatementLine>>> FetchStatementAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<AdapterResult<string>> InitiatePayoutAsync(string reference, decimal amount, string beneficiaryRef, CancellationToken ct = default);
    Task<AdapterResult<decimal>> GetBalanceAsync(CancellationToken ct = default);
}

// ---- 6. SSO / identity ----
public sealed record SsoUser(string Subject, string? Email, string? Name);
public interface ISsoAdapter
{
    Task<AdapterResult<string>> AuthorizeUrlAsync(string redirectUri, string state, CancellationToken ct = default);
    Task<AdapterResult<string>> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct = default);
    Task<AdapterResult<SsoUser>> UserInfoAsync(string accessToken, CancellationToken ct = default);
}

// ---- 7. Import / export (pipeline lives in this service; the adapter is
// the file-storage seam — where files land is config, never invented) ----
public interface IImportExportAdapter
{
    Task<AdapterResult<string>> StoreExportAsync(string fileName, string content, CancellationToken ct = default);
    Task<AdapterResult<string>> FetchImportAsync(string fileRef, CancellationToken ct = default);
}

/// <summary>Registered defaults: honest NOT_CONFIGURED, no live call.</summary>
public sealed class NotConfiguredPaymentAdapter : IPaymentGatewayAdapter
{
    public Task<AdapterResult<PaymentReceipt>> AuthorizeAsync(PaymentAuthorizeRequest r, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<PaymentReceipt>.NotConfiguredResult("PAYMENT_GATEWAY"));
    public Task<AdapterResult<PaymentReceipt>> CaptureAsync(string reference, decimal amount, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<PaymentReceipt>.NotConfiguredResult("PAYMENT_GATEWAY"));
    public Task<AdapterResult<PaymentReceipt>> RefundAsync(string reference, decimal amount, string reason, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<PaymentReceipt>.NotConfiguredResult("PAYMENT_GATEWAY"));
    public Task<AdapterResult<PaymentReceipt>> GetStatusAsync(string reference, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<PaymentReceipt>.NotConfiguredResult("PAYMENT_GATEWAY"));
}

public sealed class NotConfiguredMarketplaceAdapter : IMarketplaceAdapter
{
    public Task<AdapterResult<IReadOnlyList<ChannelOrder>>> IngestOrdersAsync(string channelCode, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<IReadOnlyList<ChannelOrder>>.NotConfiguredResult("MARKETPLACE_OMS"));
    public Task<AdapterResult<string>> AcknowledgeOrderAsync(string externalOrderId, string status, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.NotConfiguredResult("MARKETPLACE_OMS"));
    public Task<AdapterResult<string>> PushInventoryAsync(string externalSku, decimal availableQty, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.NotConfiguredResult("MARKETPLACE_OMS"));
    public Task<AdapterResult<string>> PushPriceAsync(string externalSku, decimal price, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.NotConfiguredResult("MARKETPLACE_OMS"));
}

public sealed class NotConfiguredLogisticsAdapter : ILogisticsAdapter
{
    public Task<AdapterResult<ShipmentReceipt>> CreateShipmentAsync(ShipmentRequest r, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<ShipmentReceipt>.NotConfiguredResult("LOGISTICS_COURIER"));
    public Task<AdapterResult<ShipmentReceipt>> TrackAsync(string awb, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<ShipmentReceipt>.NotConfiguredResult("LOGISTICS_COURIER"));
    public Task<AdapterResult<ShipmentReceipt>> CancelShipmentAsync(string awb, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<ShipmentReceipt>.NotConfiguredResult("LOGISTICS_COURIER"));
    public Task<AdapterResult<string>> SchedulePickupAsync(string reference, DateOnly date, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.NotConfiguredResult("LOGISTICS_COURIER"));
}

public sealed class NotConfiguredEInvoiceAdapter : IEInvoiceAdapter
{
    public Task<AdapterResult<EInvoiceReceipt>> GenerateEInvoiceAsync(EInvoiceRequest r, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<EInvoiceReceipt>.NotConfiguredResult("EINVOICE_EWAY"));
    public Task<AdapterResult<EInvoiceReceipt>> GenerateEwayAsync(string invoiceNumber, string vehicleNumber, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<EInvoiceReceipt>.NotConfiguredResult("EINVOICE_EWAY"));
    public Task<AdapterResult<EInvoiceReceipt>> CancelEInvoiceAsync(string irn, string reason, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<EInvoiceReceipt>.NotConfiguredResult("EINVOICE_EWAY"));
}

public sealed class NotConfiguredBankAdapter : IBankAdapter
{
    public Task<AdapterResult<IReadOnlyList<BankStatementLine>>> FetchStatementAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<IReadOnlyList<BankStatementLine>>.NotConfiguredResult("BANK"));
    public Task<AdapterResult<string>> InitiatePayoutAsync(string reference, decimal amount, string beneficiaryRef, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.NotConfiguredResult("BANK"));
    public Task<AdapterResult<decimal>> GetBalanceAsync(CancellationToken ct = default)
        => Task.FromResult(AdapterResult<decimal>.NotConfiguredResult("BANK"));
}

public sealed class NotConfiguredSsoAdapter : ISsoAdapter
{
    public Task<AdapterResult<string>> AuthorizeUrlAsync(string redirectUri, string state, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.NotConfiguredResult("SSO_IDENTITY"));
    public Task<AdapterResult<string>> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.NotConfiguredResult("SSO_IDENTITY"));
    public Task<AdapterResult<SsoUser>> UserInfoAsync(string accessToken, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<SsoUser>.NotConfiguredResult("SSO_IDENTITY"));
}

public sealed class NotConfiguredImportExportAdapter : IImportExportAdapter
{
    public Task<AdapterResult<string>> StoreExportAsync(string fileName, string content, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.NotConfiguredResult("IMPORT_EXPORT"));
    public Task<AdapterResult<string>> FetchImportAsync(string fileRef, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.NotConfiguredResult("IMPORT_EXPORT"));
}
