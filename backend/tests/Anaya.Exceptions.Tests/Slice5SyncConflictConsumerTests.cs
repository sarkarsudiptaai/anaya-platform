using Anaya.Exceptions.Application.Consumers;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Exceptions.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Exceptions.Tests;

/// <summary>Slice 5 (S-E4.3): a typed POS sync conflict opens exactly one
/// human exception case; redelivery is a no-op.</summary>
public sealed class Slice5SyncConflictConsumerTests
{
    private sealed class FakeInbox : IInboxStore
    {
        private readonly HashSet<string> _seen = new();
        public Task<bool> TryRecordAsync(string eventId, Guid tenantId,
            CancellationToken ct = default) =>
            Task.FromResult(_seen.Add(eventId));
    }

    private sealed class FixedTenant : ITenantProvider
    {
        public Guid TenantId { get; }
        public FixedTenant(Guid tenantId) => TenantId = tenantId;
    }

    [Fact]
    public async Task PosSyncConflict_OpensCaseOnce_RedeliveryNoOp()
    {
        var cases = new FakeExceptionCaseRepository(new List<ExceptionCase>());
        var uow = new FakeUnitOfWork();
        uow.RegisterFlush(cases.Flush);
        var outbox = new RecordingOutboxWriter();
        var tenantId = Guid.NewGuid();
        var handler = new PosSyncConflictHandler(new FakeInbox(), cases, uow,
            outbox, new FixedTenant(tenantId));
        var conflictId = Guid.NewGuid();
        var evt = new PosSyncConflictRaised(tenantId, conflictId, "SALE",
            Guid.NewGuid(), DateTimeOffset.UtcNow, "OVERSELL_RISK",
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "SKU sold 2 against a stock snapshot of 1.");

        (await handler.HandleAsync(evt)).IsSuccess.Should().BeTrue();
        (await handler.HandleAsync(evt)).IsSuccess.Should().BeTrue();

        var exceptionCase = cases.Items.Should().ContainSingle().Subject;
        exceptionCase.SourceType.Should().Be("POS_SYNC_CONFLICT");
        exceptionCase.SourceId.Should().Be(conflictId);
        exceptionCase.Status.Should().Be(ExceptionCase.Open);
        exceptionCase.Title.Should().Contain("oversell risk");
        outbox.Written.Should().ContainSingle(w =>
            w.EventType == nameof(ExceptionCaseOpened));
    }
}
