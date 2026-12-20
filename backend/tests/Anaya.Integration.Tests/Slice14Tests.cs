using Anaya.Integration.Application.Services;
using Anaya.Integration.Domain;
using Anaya.Integration.Infrastructure.Services;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Integration.Tests;

/// <summary>
/// Slice 14 (E15): signed dispatcher lifecycle (retry/backoff/DLQ/replay),
/// HMAC signing, subscription pattern routing, 7 typed adapters contract
/// vs fakes + NOT_CONFIGURED defaults, import/export pipeline validation
/// (mapping, dry-run, partial-commit, phone-first), consumer DLQ budget.
/// No vendor named, no live call anywhere in these tests.
/// </summary>
public sealed class Slice14Tests
{
    [Fact]
    public void Delivery_RetriesWithBackoff_ThenDeadLetters_ThenReplays()
    {
        var d = WebhookDelivery.CreateRouted(Guid.NewGuid(), "PosSaleCompleted",
            "evt-1", "{}", 1).Value!;
        var now = DateTimeOffset.UtcNow;
        d.RecordDispatchFailure("HTTP 500", 500, "sig", maxAttempts: 3, now)
            .IsSuccess.Should().BeTrue();
        d.Status.Should().Be(WebhookDelivery.Retrying);
        d.NextAttemptAt.Should().Be(now + TimeSpan.FromSeconds(30));
        d.RecordDispatchFailure("HTTP 500", 500, "sig", 3, now);
        d.NextAttemptAt.Should().Be(now + TimeSpan.FromSeconds(60));
        d.RecordDispatchFailure("HTTP 500", 500, "sig", 3, now);
        d.Status.Should().Be(WebhookDelivery.DeadLetter);
        d.DeadLetteredAt.Should().NotBeNull();
        d.Replay().IsSuccess.Should().BeTrue();
        d.Status.Should().Be(WebhookDelivery.Pending);
        d.Attempts.Should().Be(0);
        d.ReplayCount.Should().Be(1);
    }

    [Fact]
    public void Signer_Verifies_AndRejectsTamperAndStale()
    {
        var header = WebhookSigner.Sign("secret", 1_700_000_000, "{\"a\":1}");
        WebhookSigner.Verify("secret", header, "{\"a\":1}", 1_700_000_100)
            .Should().BeTrue();
        WebhookSigner.Verify("secret", header, "{\"a\":2}", 1_700_000_100)
            .Should().BeFalse();
        WebhookSigner.Verify("secret", header, "{\"a\":1}", 1_700_001_000)
            .Should().BeFalse();
        WebhookSigner.Verify("wrong", header, "{\"a\":1}", 1_700_000_100)
            .Should().BeFalse();
    }

    [Theory]
    [InlineData("PosSaleCompleted", "PosSaleCompleted", true)]
    [InlineData("Pos.*", "PosSaleCompleted", false)]
    [InlineData("PosSale*", "PosSaleCompleted", false)]
    [InlineData("*", "AnythingAtAll", true)]
    [InlineData("Order.*", "Order.Confirmed", true)]
    [InlineData("Order.*", "PosSaleCompleted", false)]
    public void Webhook_PatternMatch(string pattern, string eventType, bool expected)
    {
        var hook = Webhook.Create(Guid.NewGuid(), pattern,
            "https://example.com/hook").Value!;
        hook.MatchesEvent(eventType).Should().Be(expected);
    }

    [Fact]
    public void ExternalSystem_ImportExportType_Accepted()
    {
        ExternalSystem.Create("IE-1", "Import Export", "IMPORT_EXPORT", null)
            .IsSuccess.Should().BeTrue();
        AdapterCatalog.Points.Should().HaveCount(7);
    }

    [Fact]
    public async Task Adapters_NotConfiguredByDefault_FakesHonourContract()
    {
        (await new NotConfiguredPaymentAdapter().AuthorizeAsync(
            new PaymentAuthorizeRequest("R1", 100, "INR", "UPI")))
            .Status.Should().Be(AdapterResult<PaymentReceipt>.NotConfigured);
        (await new NotConfiguredMarketplaceAdapter().IngestOrdersAsync("CH"))
            .Status.Should().Be(AdapterResult<IReadOnlyList<ChannelOrder>>.NotConfigured);
        (await new NotConfiguredLogisticsAdapter().CreateShipmentAsync(
            new ShipmentRequest("R1", "700001", 1, 0)))
            .Status.Should().Be(AdapterResult<ShipmentReceipt>.NotConfigured);
        (await new NotConfiguredEInvoiceAdapter().GenerateEInvoiceAsync(
            new EInvoiceRequest("INV1", "19ABCDE1234F1Z5", null, 100, 18)))
            .Status.Should().Be(AdapterResult<EInvoiceReceipt>.NotConfigured);
        (await new NotConfiguredBankAdapter().GetBalanceAsync())
            .Status.Should().Be(AdapterResult<decimal>.NotConfigured);
        (await new NotConfiguredSsoAdapter().UserInfoAsync("t"))
            .Status.Should().Be(AdapterResult<SsoUser>.NotConfigured);
        (await new NotConfiguredImportExportAdapter().StoreExportAsync("f.csv", "x"))
            .Status.Should().Be(AdapterResult<string>.NotConfigured);

        var pay = new FakePaymentGatewayAdapter();
        (await pay.AuthorizeAsync(new PaymentAuthorizeRequest("R1", 100, "INR", "UPI")))
            .Value!.Status.Should().Be("AUTHORISED");
        (await pay.CaptureAsync("R1", 100)).Value!.Status.Should().Be("CAPTURED");
        (await pay.RefundAsync("R1", 40, "return")).Value!.Status.Should().Be("REFUNDED");
        (await pay.AuthorizeAsync(new PaymentAuthorizeRequest("R2", 0, "INR", "UPI")))
            .Status.Should().Be(AdapterResult<PaymentReceipt>.Failed);

        var market = new FakeMarketplaceAdapter();
        market.Orders.Add(new ChannelOrder("E1", "CH", "9876543210",
            new[] { new ChannelOrderLine("SKU1", 1, 99) }, 99));
        (await market.IngestOrdersAsync("CH")).Value.Should().HaveCount(1);
        (await market.PushInventoryAsync("SKU1", -1)).Status
            .Should().Be(AdapterResult<string>.Failed);

        (await new FakeLogisticsAdapter().CreateShipmentAsync(
            new ShipmentRequest("R1", "700001", 1, 0))).Value!.Awb
            .Should().NotBeNullOrEmpty();
        (await new FakeEInvoiceAdapter().GenerateEInvoiceAsync(
            new EInvoiceRequest("INV1", "", null, 100, 18))).Status
            .Should().Be(AdapterResult<EInvoiceReceipt>.Failed);
        var bank = new FakeBankAdapter();
        bank.Lines.Add(new BankStatementLine(new DateOnly(2026, 12, 20), 500, "UTR1", "sale"));
        (await bank.GetBalanceAsync()).Value.Should().Be(500);
        (await new FakeSsoAdapter().ExchangeCodeAsync("", "https://x/cb")).Status
            .Should().Be(AdapterResult<string>.Failed);
        var ie = new FakeImportExportAdapter();
        await ie.StoreExportAsync("f.csv", "a,b");
        (await ie.FetchImportAsync("f.csv")).Value.Should().Be("a,b");
    }

    [Fact]
    public void ImportPipeline_MappingValidationDryRunPartialCommit()
    {
        var rows = ImportExportPipeline.ParseRows("CSV",
            "Item Code,Item Name,MRP\nSKU1,Soap,45\nSKU2,,30\nSKU1,Dup,45\nSKU3,Bad,-5\n");
        var mapping = new Dictionary<string, string>
        {
            ["Item Code"] = "code", ["Item Name"] = "name", ["MRP"] = "mrp",
        };
        var report = ImportExportPipeline.Validate("SKU", rows, mapping);
        report.Total.Should().Be(4);
        report.Valid.Should().Be(1);
        report.Invalid.Should().Be(3);
        ImportExportPipeline.CommittableCount(report, "COMMIT_VALID", false)
            .Should().Be(1);
        ImportExportPipeline.CommittableCount(report, "ALL_OR_NOTHING", false)
            .Should().Be(0);
        ImportExportPipeline.CommittableCount(report, "COMMIT_VALID", true)
            .Should().Be(0);
    }

    [Fact]
    public void ImportPipeline_CustomerPhoneFirst_AndExportHash()
    {
        var rows = ImportExportPipeline.ParseRows("JSON",
            "[{\"phone\":\"+91 98765 43210\",\"name\":\"Meera\"},{\"phone\":\"123\"}]");
        var report = ImportExportPipeline.Validate("CUSTOMER", rows, null);
        report.Valid.Should().Be(1);
        ImportExportPipeline.NormalisePhone("+91 98765 43210")
            .Should().Be("9876543210");
        var csv = ImportExportPipeline.ToCsv(new[]
        {
            new Dictionary<string, string> { ["code"] = "SKU,1", ["name"] = "Soap" },
        });
        csv.Should().Contain("\"SKU,1\"");
        ImportExportPipeline.ContentHash(csv).Should().HaveLength(64);
    }

    [Fact]
    public void ConsumerDeadLetter_RetryBudget()
    {
        ConsumerDeadLetter.ShouldRetry(0).Should().BeTrue();
        ConsumerDeadLetter.ShouldRetry(4).Should().BeTrue();
        ConsumerDeadLetter.ShouldRetry(5).Should().BeFalse();
        ConsumerDeadLetter.DeadLetterQueue("inventory.pos-sale-completed")
            .Should().Be("inventory.pos-sale-completed.dlq");
        ConsumerDeadLetter.RetryQueue("q").Should().Be("q.retry");
    }

    [Fact]
    public void WrapPayload_VersionedEnvelope()
    {
        var wrapped = IntegrationOpsService.WrapPayload(
            "PosSaleCompleted", 2, "{\"saleId\":\"S1\"}");
        wrapped.Should().Contain("\"payloadVersion\":2");
        wrapped.Should().Contain("PosSaleCompleted");
    }
}
