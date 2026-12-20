using Anaya.Integration.Application.Services;

namespace Anaya.Integration.Infrastructure.Services;

/// <summary>
/// Slice 14 (S-E15.2): deterministic FAKE adapters for contract tests.
/// They simulate the contract shape (ids, statuses, idempotent references)
/// with no network and no vendor behaviour invented. NEVER registered as
/// the live default — DI registers the NotConfigured* adapters; a vendor
/// freeze replaces those registrations, and these fakes then prove the
/// vendor implementation honours the same contract.
/// </summary>
public sealed class FakePaymentGatewayAdapter : IPaymentGatewayAdapter
{
    private readonly Dictionary<string, PaymentReceipt> _byRef = new();
    public Task<AdapterResult<PaymentReceipt>> AuthorizeAsync(
        PaymentAuthorizeRequest r, CancellationToken ct = default)
    {
        if (r.Amount <= 0)
            return Task.FromResult(AdapterResult<PaymentReceipt>.Failure(
                "Amount must be positive."));
        var receipt = new PaymentReceipt(r.Reference, "AUTHORISED",
            $"fake-pay-{r.Reference}", r.Amount);
        _byRef[r.Reference] = receipt;
        return Task.FromResult(AdapterResult<PaymentReceipt>.Success(receipt));
    }
    public Task<AdapterResult<PaymentReceipt>> CaptureAsync(string reference,
        decimal amount, CancellationToken ct = default)
        => Transition(reference, "CAPTURED", amount);
    public Task<AdapterResult<PaymentReceipt>> RefundAsync(string reference,
        decimal amount, string reason, CancellationToken ct = default)
        => Transition(reference, "REFUNDED", amount);
    public Task<AdapterResult<PaymentReceipt>> GetStatusAsync(string reference,
        CancellationToken ct = default)
        => Task.FromResult(_byRef.TryGetValue(reference, out var r)
            ? AdapterResult<PaymentReceipt>.Success(r)
            : AdapterResult<PaymentReceipt>.Failure($"Unknown reference {reference}."));
    private Task<AdapterResult<PaymentReceipt>> Transition(string reference,
        string status, decimal amount)
    {
        if (!_byRef.TryGetValue(reference, out var existing))
            return Task.FromResult(AdapterResult<PaymentReceipt>.Failure(
                $"Unknown reference {reference}."));
        var next = existing with { Status = status, Amount = amount };
        _byRef[reference] = next;
        return Task.FromResult(AdapterResult<PaymentReceipt>.Success(next));
    }
}

public sealed class FakeMarketplaceAdapter : IMarketplaceAdapter
{
    public List<ChannelOrder> Orders { get; } = new();
    public Task<AdapterResult<IReadOnlyList<ChannelOrder>>> IngestOrdersAsync(
        string channelCode, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<IReadOnlyList<ChannelOrder>>.Success(
            Orders.Where(o => o.ChannelCode == channelCode).ToList()));
    public Task<AdapterResult<string>> AcknowledgeOrderAsync(
        string externalOrderId, string status, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.Success(
            $"ack:{externalOrderId}:{status}"));
    public Task<AdapterResult<string>> PushInventoryAsync(string externalSku,
        decimal availableQty, CancellationToken ct = default)
        => Task.FromResult(availableQty < 0
            ? AdapterResult<string>.Failure("Available qty cannot be negative.")
            : AdapterResult<string>.Success($"inv:{externalSku}:{availableQty}"));
    public Task<AdapterResult<string>> PushPriceAsync(string externalSku,
        decimal price, CancellationToken ct = default)
        => Task.FromResult(price < 0
            ? AdapterResult<string>.Failure("Price cannot be negative.")
            : AdapterResult<string>.Success($"price:{externalSku}:{price}"));
}

public sealed class FakeLogisticsAdapter : ILogisticsAdapter
{
    public Task<AdapterResult<ShipmentReceipt>> CreateShipmentAsync(
        ShipmentRequest r, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<ShipmentReceipt>.Success(
            new ShipmentReceipt(r.Reference, $"FAKE-AWB-{r.Reference}",
                "CREATED", null)));
    public Task<AdapterResult<ShipmentReceipt>> TrackAsync(string awb,
        CancellationToken ct = default)
        => Task.FromResult(AdapterResult<ShipmentReceipt>.Success(
            new ShipmentReceipt(awb, awb, "IN_TRANSIT", null)));
    public Task<AdapterResult<ShipmentReceipt>> CancelShipmentAsync(string awb,
        CancellationToken ct = default)
        => Task.FromResult(AdapterResult<ShipmentReceipt>.Success(
            new ShipmentReceipt(awb, awb, "CANCELLED", null)));
    public Task<AdapterResult<string>> SchedulePickupAsync(string reference,
        DateOnly date, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.Success(
            $"pickup:{reference}:{date:yyyy-MM-dd}"));
}

public sealed class FakeEInvoiceAdapter : IEInvoiceAdapter
{
    public Task<AdapterResult<EInvoiceReceipt>> GenerateEInvoiceAsync(
        EInvoiceRequest r, CancellationToken ct = default)
        => Task.FromResult(string.IsNullOrWhiteSpace(r.SellerGstin)
            ? AdapterResult<EInvoiceReceipt>.Failure("Seller GSTIN is required.")
            : AdapterResult<EInvoiceReceipt>.Success(new EInvoiceReceipt(
                r.InvoiceNumber, $"FAKE-IRN-{r.InvoiceNumber}", null, "GENERATED")));
    public Task<AdapterResult<EInvoiceReceipt>> GenerateEwayAsync(
        string invoiceNumber, string vehicleNumber, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<EInvoiceReceipt>.Success(
            new EInvoiceReceipt(invoiceNumber, null,
                $"FAKE-EWAY-{invoiceNumber}", "GENERATED")));
    public Task<AdapterResult<EInvoiceReceipt>> CancelEInvoiceAsync(string irn,
        string reason, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<EInvoiceReceipt>.Success(
            new EInvoiceReceipt(irn, irn, null, "CANCELLED")));
}

public sealed class FakeBankAdapter : IBankAdapter
{
    public List<BankStatementLine> Lines { get; } = new();
    public Task<AdapterResult<IReadOnlyList<BankStatementLine>>> FetchStatementAsync(
        DateOnly from, DateOnly to, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<IReadOnlyList<BankStatementLine>>.Success(
            Lines.Where(l => l.Date >= from && l.Date <= to).ToList()));
    public Task<AdapterResult<string>> InitiatePayoutAsync(string reference,
        decimal amount, string beneficiaryRef, CancellationToken ct = default)
        => Task.FromResult(amount <= 0
            ? AdapterResult<string>.Failure("Amount must be positive.")
            : AdapterResult<string>.Success($"payout:{reference}"));
    public Task<AdapterResult<decimal>> GetBalanceAsync(CancellationToken ct = default)
        => Task.FromResult(AdapterResult<decimal>.Success(Lines.Sum(l => l.Amount)));
}

public sealed class FakeSsoAdapter : ISsoAdapter
{
    public Task<AdapterResult<string>> AuthorizeUrlAsync(string redirectUri,
        string state, CancellationToken ct = default)
        => Task.FromResult(AdapterResult<string>.Success(
            $"https://sso.invalid/authorize?redirect_uri={Uri.EscapeDataString(redirectUri)}&state={state}"));
    public Task<AdapterResult<string>> ExchangeCodeAsync(string code,
        string redirectUri, CancellationToken ct = default)
        => Task.FromResult(string.IsNullOrWhiteSpace(code)
            ? AdapterResult<string>.Failure("Code is required.")
            : AdapterResult<string>.Success($"fake-token-{code}"));
    public Task<AdapterResult<SsoUser>> UserInfoAsync(string accessToken,
        CancellationToken ct = default)
        => Task.FromResult(AdapterResult<SsoUser>.Success(
            new SsoUser("fake-subject", null, "Fake User")));
}

public sealed class FakeImportExportAdapter : IImportExportAdapter
{
    public Dictionary<string, string> Files { get; } = new();
    public Task<AdapterResult<string>> StoreExportAsync(string fileName,
        string content, CancellationToken ct = default)
    {
        Files[fileName] = content;
        return Task.FromResult(AdapterResult<string>.Success(
            $"fake-store://{fileName}"));
    }
    public Task<AdapterResult<string>> FetchImportAsync(string fileRef,
        CancellationToken ct = default)
        => Task.FromResult(Files.TryGetValue(fileRef, out var content)
            ? AdapterResult<string>.Success(content)
            : AdapterResult<string>.Failure($"Unknown file {fileRef}."));
}
