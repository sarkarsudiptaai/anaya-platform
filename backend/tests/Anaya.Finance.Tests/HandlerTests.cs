using System.Linq.Expressions;
using Anaya.Finance.Application;
using Anaya.Finance.Application.Commands.BankAccounts;
using Anaya.Finance.Application.Commands.Budgets;
using Anaya.Finance.Application.Commands.GlAccounts;
using Anaya.Finance.Application.Commands.JournalEntries;
using Anaya.Finance.Application.Commands.Payables;
using Anaya.Finance.Application.Commands.Payments;
using Anaya.Finance.Application.Commands.Receivables;
using Anaya.Finance.Application.Commands.Settlements;
using Anaya.Finance.Application.Queries.BankAccounts;
using Anaya.Finance.Application.Queries.Budgets;
using Anaya.Finance.Application.Queries.GlAccounts;
using Anaya.Finance.Application.Queries.JournalEntries;
using Anaya.Finance.Application.Queries.Payables;
using Anaya.Finance.Application.Queries.Payments;
using Anaya.Finance.Application.Queries.Receivables;
using Anaya.Finance.Application.Queries.Settlements;
using Anaya.Finance.Application.Repositories;
using Anaya.Finance.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Finance.Tests;

/// <summary>
/// Handler tests for the Finance service, against hand-written in-memory fake
/// repositories — no Moq, no database. The ValidationBehavior pipeline is
/// NOT exercised here (see ValidatorTests); these tests prove handler logic:
/// the GL account lifecycle (guarded delete: child accounts and journal
/// lines both 409), the journal lifecycle (DRAFT → POSTED → REVERSED, the
/// balance rule, lines only on DRAFT entries against ACTIVE accounts, the
/// idempotency replay returning the original entry), the payable/receivable
/// lifecycle (OPEN → PARTIAL → PAID by payments, OVERDUE by the sweep, the
/// outstanding-amount cap), the settlement lifecycle (completion is a
/// recorded decision, reconciled only once completed), and that every outbox
/// write forwards the entity's real id (the Catalog v1 Guid.Empty bug must
/// not recur).
///
/// VERIFIED handler surface (read from Anaya.Finance.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets):
///   Commands (32): Create/Update/Delete/Activate/DeactivateGlAccount,
///     Create/Update/DeleteJournalEntry, Add/RemoveJournalLine,
///     Post/ReverseJournalEntry, Create/UpdatePayable,
///     MarkOverduePayables, Create/UpdateReceivable,
///     MarkOverdueReceivables, CreatePayment, Create/Complete/Fail/
///     ReconcileSettlement, Create/Update/Delete/Activate/Deactivate
///     BankAccount, Create/Update/Delete/ApproveBudget.
///   Queries (17): Get/List for all eight aggregates, plus
///     ListJournalLines (404 when the entry does not exist).
///   Consumers (0): Finance publishes only — money legs arrive through
///     this API by operator/system calls, not by inbound events (a consumer
///     on Procurement's InvoiceMatched, Orders' OrderConfirmed or POS's
///     PosSaleCompleted would need the posting rules, which the chart of
///     accounts cannot give until the Phase 6 freeze). IInboxStore exists
///     only because Infrastructure's EfInboxStore implements it (the
///     Warehouse lesson); the DB tests still prove it records exactly once.
///   Outbox events (9, Shared.Contracts): GlAccountCreated (aggregate
///     "GlAccount"), JournalEntryPosted / JournalEntryReversed (aggregate
///     "JournalEntry"), PayableCreated ("Payable"), ReceivableCreated
///     ("Receivable"), PaymentRecorded ("Payment"), SettlementCompleted
///     ("Settlement"), BankAccountCreated ("BankAccount"), BudgetApproved
///     ("Budget"). No event on a DRAFT journal entry's creation, on any
///     update/activate/deactivate/delete, on the overdue sweeps, on
///     settlement creation/failure/reconciliation, or on budget
///     creation/update/delete — those are bookkeeping, not cross-service
///     facts. Only CreateJournalEntry carries an idempotency key: a repeat
///     returns the original entry with IsReplay, 200 over HTTP (the
///     2026-12-04 convention); a second payable for the same invoice is a
///     second payable, not a replay.
///   One in-memory-only caveat, documented where it bites: the fake unit
///     of work has no transaction, so a handler that mutates entities and
///     then fails leaves the mutations in memory. The payment handler
///     applies the parent's status before writing the outbox row, so a
///     failed outbox write (impossible with the recording fake) would
///     leave the parent moved. No test asserts parent state after a
///     failed payment command — it asserts the failure result instead.
///   A second in-memory difference, handled by the fakes (see
///     <see cref="InMemoryRepository{T}"/>): EF Core queries do not see
///     entities added but not yet saved. The fake therefore stages added
///     entities until SaveChangesAsync, exactly like EF.
/// </summary>
public sealed class HandlerTests
{
    // ------------------------------------------------------------------
    // GL accounts.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateGlAccount_Succeeds_EmitsGlAccountCreated_WithRealId()
    {
        var world = new World();

        var result = await world.CreateGlAccountHandler().Handle(
            new CreateGlAccountCommand(new CreateGlAccountRequest(
                "1000", "Cash", GlAccount.Asset, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("1000");
        result.Value.Status.Should().Be(GlAccount.Active);
        world.GlAccounts.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("GlAccount");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(GlAccountCreated));
        var evt = (GlAccountCreated)payload;
        evt.GlAccountId.Should().Be(result.Value.Id);
        evt.Code.Should().Be("1000");
        evt.AccountType.Should().Be(GlAccount.Asset);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateGlAccount_WithParent_Succeeds()
    {
        var world = new World();
        var parent = world.SeedGlAccount("1000");

        var result = await world.CreateGlAccountHandler().Handle(
            new CreateGlAccountCommand(new CreateGlAccountRequest(
                "1100", "Petty Cash", GlAccount.Asset, parent.Id)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ParentId.Should().Be(parent.Id);
    }

    [Fact]
    public async Task CreateGlAccount_UnknownParent_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateGlAccountHandler().Handle(
            new CreateGlAccountCommand(new CreateGlAccountRequest(
                "1100", "Petty Cash", GlAccount.Asset, Guid.NewGuid())),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.GlAccounts.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateGlAccount_DuplicateCode_ReturnsConflict()
    {
        var world = new World();
        world.SeedGlAccount("1000");

        var duplicate = await world.CreateGlAccountHandler().Handle(
            new CreateGlAccountCommand(new CreateGlAccountRequest(
                "1000", "Cash Again", GlAccount.Asset, null)),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
        world.GlAccounts.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateGlAccount_EmptyCode_ReturnsFailure()
    {
        var world = new World();

        var result = await world.CreateGlAccountHandler().Handle(
            new CreateGlAccountCommand(new CreateGlAccountRequest(
                "", "Cash", GlAccount.Asset, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.GlAccounts.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateGlAccount_InvalidAccountType_ReturnsFailure()
    {
        var world = new World();

        var result = await world.CreateGlAccountHandler().Handle(
            new CreateGlAccountCommand(new CreateGlAccountRequest(
                "1000", "Cash", "OTHER", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.GlAccounts.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateGlAccount_Succeeds_NameOnly_TypeUnchanged_NoEvent()
    {
        var world = new World();
        var account = world.SeedGlAccount("1000", GlAccount.Asset);

        var result = await world.UpdateGlAccountHandler().Handle(
            new UpdateGlAccountCommand(account.Id,
                new UpdateGlAccountRequest("Cash in Hand")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("Cash in Hand");
        result.Value.AccountType.Should().Be(GlAccount.Asset);
        result.Value.Code.Should().Be("1000");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateGlAccount_UnknownAccount_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateGlAccountHandler().Handle(
            new UpdateGlAccountCommand(Guid.NewGuid(),
                new UpdateGlAccountRequest("Cash in Hand")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task UpdateGlAccount_EmptyName_ReturnsFailure()
    {
        var world = new World();
        var account = world.SeedGlAccount("1000");

        var result = await world.UpdateGlAccountHandler().Handle(
            new UpdateGlAccountCommand(account.Id,
                new UpdateGlAccountRequest("")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        account.Name.Should().Be("Cash");
    }

    [Fact]
    public async Task DeleteGlAccount_Unused_Succeeds()
    {
        var world = new World();
        var account = world.SeedGlAccount("1000");

        var result = await world.DeleteGlAccountHandler().Handle(
            new DeleteGlAccountCommand(account.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.GlAccounts.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteGlAccount_WithChildAccount_ReturnsConflict()
    {
        var world = new World();
        var parent = world.SeedGlAccount("1000");
        world.SeedGlAccount("1100", parentId: parent.Id);

        var result = await world.DeleteGlAccountHandler().Handle(
            new DeleteGlAccountCommand(parent.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.GlAccounts.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task DeleteGlAccount_WithJournalLine_ReturnsConflict()
    {
        var world = new World();
        var account = world.SeedGlAccount("1000");
        var entry = world.SeedJournalEntry("JE-1");
        world.SeedJournalLine(entry.Id, account.Id, 100m, 0m);

        var result = await world.DeleteGlAccountHandler().Handle(
            new DeleteGlAccountCommand(account.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.GlAccounts.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteGlAccount_UnknownAccount_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteGlAccountHandler().Handle(
            new DeleteGlAccountCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ActivateGlAccount_FromInactive_Succeeds_NoEvent()
    {
        var world = new World();
        var account = world.SeedGlAccount("1000");
        await world.DeactivateGlAccountHandler().Handle(
            new DeactivateGlAccountCommand(account.Id), CancellationToken.None);

        var result = await world.ActivateGlAccountHandler().Handle(
            new ActivateGlAccountCommand(account.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(GlAccount.Active);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ActivateGlAccount_WhenActive_ReturnsValidation()
    {
        var world = new World();
        var account = world.SeedGlAccount("1000");

        var result = await world.ActivateGlAccountHandler().Handle(
            new ActivateGlAccountCommand(account.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ActivateGlAccount_UnknownAccount_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ActivateGlAccountHandler().Handle(
            new ActivateGlAccountCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeactivateGlAccount_FromActive_Succeeds_NoEvent()
    {
        var world = new World();
        var account = world.SeedGlAccount("1000");

        var result = await world.DeactivateGlAccountHandler().Handle(
            new DeactivateGlAccountCommand(account.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(GlAccount.Inactive);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeactivateGlAccount_WhenInactive_ReturnsValidation()
    {
        var world = new World();
        var account = world.SeedGlAccount("1000");
        await world.DeactivateGlAccountHandler().Handle(
            new DeactivateGlAccountCommand(account.Id), CancellationToken.None);

        var result = await world.DeactivateGlAccountHandler().Handle(
            new DeactivateGlAccountCommand(account.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DeactivateGlAccount_UnknownAccount_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeactivateGlAccountHandler().Handle(
            new DeactivateGlAccountCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Journal entries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateJournalEntry_Succeeds_StartsDraft_NoEvent()
    {
        var world = new World();
        var sourceId = Guid.NewGuid();

        var result = await world.CreateJournalEntryHandler().Handle(
            new CreateJournalEntryCommand(new CreateJournalEntryRequest(
                "JE-1", new DateOnly(2026, 12, 4), "MANUAL", sourceId, "Day sale", "KEY-1")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.EntryNumber.Should().Be("JE-1");
        result.Value.Status.Should().Be(JournalEntry.Draft);
        result.Value.SourceId.Should().Be(sourceId);
        result.Value.IdempotencyKey.Should().Be("KEY-1");
        world.Entries.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateJournalEntry_DuplicateEntryNumber_ReturnsConflict()
    {
        var world = new World();
        world.SeedJournalEntry("JE-1");

        var duplicate = await world.CreateJournalEntryHandler().Handle(
            new CreateJournalEntryCommand(new CreateJournalEntryRequest(
                "JE-1", new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, null)),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Entries.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateJournalEntry_RepeatedIdempotencyKey_ReturnsOriginal_IsReplay()
    {
        var world = new World();

        var first = await world.CreateJournalEntryHandler().Handle(
            new CreateJournalEntryCommand(new CreateJournalEntryRequest(
                "JE-1", new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, "KEY-1")),
            CancellationToken.None);
        first.IsSuccess.Should().BeTrue();

        var replay = await world.CreateJournalEntryHandler().Handle(
            new CreateJournalEntryCommand(new CreateJournalEntryRequest(
                "JE-2", new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, "KEY-1")),
            CancellationToken.None);

        replay.IsSuccess.Should().BeTrue();
        replay.IsReplay.Should().BeTrue();
        replay.Value!.Id.Should().Be(first.Value!.Id);
        replay.Value.EntryNumber.Should().Be("JE-1");
        world.Entries.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateJournalEntry_EmptyEntryNumber_ReturnsFailure()
    {
        var world = new World();

        var result = await world.CreateJournalEntryHandler().Handle(
            new CreateJournalEntryCommand(new CreateJournalEntryRequest(
                "", new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Entries.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateJournalEntry_Draft_Succeeds_NoEvent()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");

        var result = await world.UpdateJournalEntryHandler().Handle(
            new UpdateJournalEntryCommand(entry.Id,
                new UpdateJournalEntryRequest("Corrected", new DateOnly(2026, 12, 5))),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Narration.Should().Be("Corrected");
        result.Value.EntryDate.Should().Be(new DateOnly(2026, 12, 5));
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateJournalEntry_Posted_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        world.SeedJournalLine(entry.Id, account.Id, 100m, 0m);
        world.SeedJournalLine(entry.Id, account.Id, 0m, 100m);
        await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(entry.Id), CancellationToken.None);

        var result = await world.UpdateJournalEntryHandler().Handle(
            new UpdateJournalEntryCommand(entry.Id,
                new UpdateJournalEntryRequest("Corrected", new DateOnly(2026, 12, 5))),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        entry.Narration.Should().BeNull();
    }

    [Fact]
    public async Task UpdateJournalEntry_UnknownEntry_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateJournalEntryHandler().Handle(
            new UpdateJournalEntryCommand(Guid.NewGuid(),
                new UpdateJournalEntryRequest("Corrected", new DateOnly(2026, 12, 5))),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteJournalEntry_Draft_RemovesLinesInSameUnitOfWork()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        world.SeedJournalLine(entry.Id, account.Id, 100m, 0m);
        world.SeedJournalLine(entry.Id, account.Id, 0m, 100m);

        var result = await world.DeleteJournalEntryHandler().Handle(
            new DeleteJournalEntryCommand(entry.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Entries.Items.Should().BeEmpty();
        world.Lines.Items.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task DeleteJournalEntry_Posted_ReturnsValidation_LinesKept()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        world.SeedJournalLine(entry.Id, account.Id, 100m, 0m);
        world.SeedJournalLine(entry.Id, account.Id, 0m, 100m);
        await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(entry.Id), CancellationToken.None);

        var result = await world.DeleteJournalEntryHandler().Handle(
            new DeleteJournalEntryCommand(entry.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Entries.Items.Should().ContainSingle();
        world.Lines.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task DeleteJournalEntry_UnknownEntry_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteJournalEntryHandler().Handle(
            new DeleteJournalEntryCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Journal lines.
    // ------------------------------------------------------------------

    [Fact]
    public async Task AddJournalLine_Debit_Succeeds_NoEvent()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");

        var result = await world.AddJournalLineHandler().Handle(
            new AddJournalLineCommand(entry.Id,
                new AddJournalLineRequest(account.Id, 330m, 0m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.JournalEntryId.Should().Be(entry.Id);
        result.Value.GlAccountId.Should().Be(account.Id);
        result.Value.Debit.Should().Be(330m);
        result.Value.Credit.Should().Be(0m);
        world.Lines.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task AddJournalLine_UnknownEntry_ReturnsNotFound()
    {
        var world = new World();
        var account = world.SeedGlAccount("1000");

        var result = await world.AddJournalLineHandler().Handle(
            new AddJournalLineCommand(Guid.NewGuid(),
                new AddJournalLineRequest(account.Id, 100m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Lines.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddJournalLine_PostedEntry_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        world.SeedJournalLine(entry.Id, account.Id, 100m, 0m);
        world.SeedJournalLine(entry.Id, account.Id, 0m, 100m);
        await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(entry.Id), CancellationToken.None);

        var result = await world.AddJournalLineHandler().Handle(
            new AddJournalLineCommand(entry.Id,
                new AddJournalLineRequest(account.Id, 50m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Lines.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task AddJournalLine_UnknownAccount_ReturnsNotFound()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");

        var result = await world.AddJournalLineHandler().Handle(
            new AddJournalLineCommand(entry.Id,
                new AddJournalLineRequest(Guid.NewGuid(), 100m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Lines.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddJournalLine_InactiveAccount_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        account.Deactivate();

        var result = await world.AddJournalLineHandler().Handle(
            new AddJournalLineCommand(entry.Id,
                new AddJournalLineRequest(account.Id, 100m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Lines.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddJournalLine_BothSides_ReturnsFailure()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");

        var result = await world.AddJournalLineHandler().Handle(
            new AddJournalLineCommand(entry.Id,
                new AddJournalLineRequest(account.Id, 100m, 100m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Lines.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddJournalLine_NeitherSide_ReturnsFailure()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");

        var result = await world.AddJournalLineHandler().Handle(
            new AddJournalLineCommand(entry.Id,
                new AddJournalLineRequest(account.Id, 0m, 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Lines.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveJournalLine_Draft_Succeeds()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        var line = world.SeedJournalLine(entry.Id, account.Id, 100m, 0m);

        var result = await world.RemoveJournalLineHandler().Handle(
            new RemoveJournalLineCommand(entry.Id, line.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Lines.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveJournalLine_UnknownEntry_ReturnsNotFound()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        var line = world.SeedJournalLine(entry.Id, account.Id, 100m, 0m);

        var result = await world.RemoveJournalLineHandler().Handle(
            new RemoveJournalLineCommand(Guid.NewGuid(), line.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Lines.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task RemoveJournalLine_PostedEntry_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        var line = world.SeedJournalLine(entry.Id, account.Id, 100m, 0m);
        world.SeedJournalLine(entry.Id, account.Id, 0m, 100m);
        await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(entry.Id), CancellationToken.None);

        var result = await world.RemoveJournalLineHandler().Handle(
            new RemoveJournalLineCommand(entry.Id, line.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Lines.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task RemoveJournalLine_UnknownLine_ReturnsNotFound()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");

        var result = await world.RemoveJournalLineHandler().Handle(
            new RemoveJournalLineCommand(entry.Id, Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RemoveJournalLine_LineOfAnotherEntry_ReturnsNotFound()
    {
        var world = new World();
        var entry1 = world.SeedJournalEntry("JE-1");
        var entry2 = world.SeedJournalEntry("JE-2");
        var account = world.SeedGlAccount("1000");
        var line = world.SeedJournalLine(entry1.Id, account.Id, 100m, 0m);

        var result = await world.RemoveJournalLineHandler().Handle(
            new RemoveJournalLineCommand(entry2.Id, line.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Lines.Items.Should().ContainSingle();
    }

    // ------------------------------------------------------------------
    // Post / reverse.
    // ------------------------------------------------------------------

    [Fact]
    public async Task PostJournalEntry_Balanced_Succeeds_EmitsPosted_WithTotals()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        world.SeedJournalLine(entry.Id, account.Id, 330m, 0m);
        world.SeedJournalLine(entry.Id, account.Id, 0m, 330m);

        var result = await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(entry.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(JournalEntry.Posted);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("JournalEntry");
        aggregateId.Should().Be(entry.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(JournalEntryPosted));
        var evt = (JournalEntryPosted)payload;
        evt.JournalEntryId.Should().Be(entry.Id);
        evt.TotalDebit.Should().Be(330m);
        evt.TotalCredit.Should().Be(330m);
        evt.SourceType.Should().Be(entry.SourceType);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task PostJournalEntry_Unbalanced_ReturnsValidation_StaysDraft()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        world.SeedJournalLine(entry.Id, account.Id, 330m, 0m);
        world.SeedJournalLine(entry.Id, account.Id, 0m, 300m);

        var result = await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(entry.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        entry.Status.Should().Be(JournalEntry.Draft);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task PostJournalEntry_NoLines_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");

        var result = await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(entry.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        entry.Status.Should().Be(JournalEntry.Draft);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task PostJournalEntry_UnknownEntry_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task PostJournalEntry_Twice_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        world.SeedJournalLine(entry.Id, account.Id, 100m, 0m);
        world.SeedJournalLine(entry.Id, account.Id, 0m, 100m);
        await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(entry.Id), CancellationToken.None);
        world.Outbox.Written.Clear();

        var result = await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(entry.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ReverseJournalEntry_Posted_Succeeds_EmitsReversed()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");
        var account = world.SeedGlAccount("1000");
        world.SeedJournalLine(entry.Id, account.Id, 100m, 0m);
        world.SeedJournalLine(entry.Id, account.Id, 0m, 100m);
        await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(entry.Id), CancellationToken.None);
        world.Outbox.Written.Clear();

        var result = await world.ReverseJournalEntryHandler().Handle(
            new ReverseJournalEntryCommand(entry.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(JournalEntry.Reversed);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("JournalEntry");
        aggregateId.Should().Be(entry.Id);
        eventType.Should().Be(nameof(JournalEntryReversed));
        var evt = (JournalEntryReversed)payload;
        evt.JournalEntryId.Should().Be(entry.Id);
        evt.TenantId.Should().Be(world.TenantId);
    }

    [Fact]
    public async Task ReverseJournalEntry_Draft_ReturnsValidation()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");

        var result = await world.ReverseJournalEntryHandler().Handle(
            new ReverseJournalEntryCommand(entry.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        entry.Status.Should().Be(JournalEntry.Draft);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ReverseJournalEntry_UnknownEntry_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ReverseJournalEntryHandler().Handle(
            new ReverseJournalEntryCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Payables.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreatePayable_Succeeds_EmitsPayableCreated_WithRealId()
    {
        var world = new World();
        var supplierId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();

        var result = await world.CreatePayableHandler().Handle(
            new CreatePayableCommand(new CreatePayableRequest(
                supplierId, invoiceId, 1780m, new DateOnly(2026, 12, 31))),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SupplierId.Should().Be(supplierId);
        result.Value.InvoiceId.Should().Be(invoiceId);
        result.Value.Status.Should().Be(Payable.Open);
        world.Payables.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Payable");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(PayableCreated));
        var evt = (PayableCreated)payload;
        evt.PayableId.Should().Be(result.Value.Id);
        evt.SupplierId.Should().Be(supplierId);
        evt.InvoiceId.Should().Be(invoiceId);
        evt.Amount.Should().Be(1780m);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreatePayable_SameInvoiceTwice_CreatesTwoPayables_NoReplay()
    {
        var world = new World();
        var supplierId = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();

        var first = await world.CreatePayableHandler().Handle(
            new CreatePayableCommand(new CreatePayableRequest(
                supplierId, invoiceId, 1780m, new DateOnly(2026, 12, 31))),
            CancellationToken.None);
        var second = await world.CreatePayableHandler().Handle(
            new CreatePayableCommand(new CreatePayableRequest(
                supplierId, invoiceId, 1780m, new DateOnly(2026, 12, 31))),
            CancellationToken.None);

        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue();
        second.IsReplay.Should().BeFalse();
        second.Value!.Id.Should().NotBe(first.Value!.Id);
        world.Payables.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task CreatePayable_ZeroAmount_ReturnsFailure()
    {
        var world = new World();

        var result = await world.CreatePayableHandler().Handle(
            new CreatePayableCommand(new CreatePayableRequest(
                Guid.NewGuid(), Guid.NewGuid(), 0m, new DateOnly(2026, 12, 31))),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Payables.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdatePayable_Open_Succeeds_NoEvent()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m, new DateOnly(2026, 12, 31));

        var result = await world.UpdatePayableHandler().Handle(
            new UpdatePayableCommand(payable.Id,
                new UpdatePayableRequest(1800m, new DateOnly(2027, 1, 15))),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Amount.Should().Be(1800m);
        result.Value.DueDate.Should().Be(new DateOnly(2027, 1, 15));
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdatePayable_Partial_ReturnsValidation()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m, new DateOnly(2026, 12, 31));
        payable.ApplyPayment(1000m);

        var result = await world.UpdatePayableHandler().Handle(
            new UpdatePayableCommand(payable.Id,
                new UpdatePayableRequest(1800m, new DateOnly(2027, 1, 15))),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        payable.Amount.Should().Be(1780m);
    }

    [Fact]
    public async Task UpdatePayable_UnknownPayable_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdatePayableHandler().Handle(
            new UpdatePayableCommand(Guid.NewGuid(),
                new UpdatePayableRequest(1800m, new DateOnly(2027, 1, 15))),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task MarkOverduePayables_MarksPastDueOpenAndPartial_ReturnsCount()
    {
        var world = new World();
        var past = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var future = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1));
        var overdueOpen = world.SeedPayable(100m, past);
        var overduePartial = world.SeedPayable(200m, past);
        overduePartial.ApplyPayment(50m);
        var dueToday = world.SeedPayable(300m, today);
        var dueFuture = world.SeedPayable(400m, future);
        var paid = world.SeedPayable(500m, past);
        paid.ApplyPayment(500m);

        var result = await world.MarkOverduePayablesHandler().Handle(
            new MarkOverduePayablesCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(2);
        overdueOpen.Status.Should().Be(Payable.Overdue);
        overduePartial.Status.Should().Be(Payable.Overdue);
        dueToday.Status.Should().Be(Payable.Open);
        dueFuture.Status.Should().Be(Payable.Open);
        paid.Status.Should().Be(Payable.Paid);
        world.Outbox.Written.Should().BeEmpty();
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task MarkOverduePayables_NothingDue_ReturnsZero_NoSave()
    {
        var world = new World();
        world.SeedPayable(100m, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)));

        var result = await world.MarkOverduePayablesHandler().Handle(
            new MarkOverduePayablesCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(0);
        world.Uow.SaveChangesCalls.Should().Be(0);
    }

    // ------------------------------------------------------------------
    // Receivables.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateReceivable_Succeeds_EmitsReceivableCreated_WithRealId()
    {
        var world = new World();
        var customerId = Guid.NewGuid();
        var orderId = Guid.NewGuid();

        var result = await world.CreateReceivableHandler().Handle(
            new CreateReceivableCommand(new CreateReceivableRequest(
                customerId, orderId, 2500m, new DateOnly(2026, 12, 31))),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.B2bCustomerId.Should().Be(customerId);
        result.Value.OrderId.Should().Be(orderId);
        result.Value.Status.Should().Be(Receivable.Open);
        world.Receivables.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Receivable");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(ReceivableCreated));
        var evt = (ReceivableCreated)payload;
        evt.ReceivableId.Should().Be(result.Value.Id);
        evt.B2bCustomerId.Should().Be(customerId);
        evt.OrderId.Should().Be(orderId);
        evt.Amount.Should().Be(2500m);
        evt.TenantId.Should().Be(world.TenantId);
    }

    [Fact]
    public async Task CreateReceivable_NullLinks_Succeeds()
    {
        var world = new World();

        var result = await world.CreateReceivableHandler().Handle(
            new CreateReceivableCommand(new CreateReceivableRequest(
                null, null, 2500m, new DateOnly(2026, 12, 31))),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.B2bCustomerId.Should().BeNull();
    }

    [Fact]
    public async Task CreateReceivable_ZeroAmount_ReturnsFailure()
    {
        var world = new World();

        var result = await world.CreateReceivableHandler().Handle(
            new CreateReceivableCommand(new CreateReceivableRequest(
                null, null, 0m, new DateOnly(2026, 12, 31))),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Receivables.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateReceivable_Open_Succeeds_NoEvent()
    {
        var world = new World();
        var receivable = world.SeedReceivable(2500m, new DateOnly(2026, 12, 31));

        var result = await world.UpdateReceivableHandler().Handle(
            new UpdateReceivableCommand(receivable.Id,
                new UpdateReceivableRequest(2600m, new DateOnly(2027, 1, 15))),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Amount.Should().Be(2600m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateReceivable_Partial_ReturnsValidation()
    {
        var world = new World();
        var receivable = world.SeedReceivable(2500m, new DateOnly(2026, 12, 31));
        receivable.ApplyPayment(1000m);

        var result = await world.UpdateReceivableHandler().Handle(
            new UpdateReceivableCommand(receivable.Id,
                new UpdateReceivableRequest(2600m, new DateOnly(2027, 1, 15))),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        receivable.Amount.Should().Be(2500m);
    }

    [Fact]
    public async Task UpdateReceivable_UnknownReceivable_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateReceivableHandler().Handle(
            new UpdateReceivableCommand(Guid.NewGuid(),
                new UpdateReceivableRequest(2600m, new DateOnly(2027, 1, 15))),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task MarkOverdueReceivables_MarksPastDue_ReturnsCount()
    {
        var world = new World();
        var past = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var future = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1));
        var overdue = world.SeedReceivable(100m, past);
        var notYet = world.SeedReceivable(200m, future);

        var result = await world.MarkOverdueReceivablesHandler().Handle(
            new MarkOverdueReceivablesCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(1);
        overdue.Status.Should().Be(Receivable.Overdue);
        notYet.Status.Should().Be(Receivable.Open);
        world.Outbox.Written.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // Payments.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreatePayment_PayablePartial_Succeeds_EmitsPaymentRecorded_WithOutstandingAfter()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m, new DateOnly(2026, 12, 31));

        var result = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                payable.Id, null, 1000m, Payment.Bank, DateTimeOffset.UtcNow, "NEFT-1")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.PayableId.Should().Be(payable.Id);
        result.Value.Amount.Should().Be(1000m);
        payable.Status.Should().Be(Payable.Partial);
        world.Payments.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Payment");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(PaymentRecorded));
        var evt = (PaymentRecorded)payload;
        evt.PaymentId.Should().Be(result.Value.Id);
        evt.PayableId.Should().Be(payable.Id);
        evt.ReceivableId.Should().BeNull();
        evt.Amount.Should().Be(1000m);
        evt.Method.Should().Be(Payment.Bank);
        evt.Reference.Should().Be("NEFT-1");
        evt.OutstandingAfter.Should().Be(780m);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreatePayment_PayableFull_SetsPaid()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m, new DateOnly(2026, 12, 31));

        var result = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                payable.Id, null, 1780m, Payment.Cash, DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        payable.Status.Should().Be(Payable.Paid);
        var evt = (PaymentRecorded)world.Outbox.Written[0].Payload;
        evt.OutstandingAfter.Should().Be(0m);
    }

    [Fact]
    public async Task CreatePayment_SecondPayment_UsesRemainingOutstanding()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m, new DateOnly(2026, 12, 31));
        await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                payable.Id, null, 1000m, Payment.Cash, DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        var second = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                payable.Id, null, 780m, Payment.Upi, DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        payable.Status.Should().Be(Payable.Paid);
        world.Payments.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task CreatePayment_ExceedsOutstanding_ReturnsValidation_NoPaymentRow()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m, new DateOnly(2026, 12, 31));
        await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                payable.Id, null, 1000m, Payment.Cash, DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        var over = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                payable.Id, null, 1000m, Payment.Cash, DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        over.IsFailure.Should().BeTrue();
        over.Error!.Code.Should().Be("validation");
        payable.Status.Should().Be(Payable.Partial);
        world.Payments.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task CreatePayment_OverduePayable_PaymentStillMovesItToPaid()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m,
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)));
        await world.MarkOverduePayablesHandler().Handle(
            new MarkOverduePayablesCommand(), CancellationToken.None);
        payable.Status.Should().Be(Payable.Overdue);

        var result = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                payable.Id, null, 1780m, Payment.Bank, DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        payable.Status.Should().Be(Payable.Paid);
    }

    [Fact]
    public async Task CreatePayment_UnknownPayable_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                Guid.NewGuid(), null, 100m, Payment.Cash, DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Payments.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task CreatePayment_ReceivablePartial_Succeeds_EmitsEvent()
    {
        var world = new World();
        var receivable = world.SeedReceivable(2500m, new DateOnly(2026, 12, 31));

        var result = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                null, receivable.Id, 1000m, Payment.Card, DateTimeOffset.UtcNow, "CARD-1")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        receivable.Status.Should().Be(Receivable.Partial);
        var evt = (PaymentRecorded)world.Outbox.Written[0].Payload;
        evt.ReceivableId.Should().Be(receivable.Id);
        evt.PayableId.Should().BeNull();
        evt.OutstandingAfter.Should().Be(1500m);
    }

    [Fact]
    public async Task CreatePayment_ReceivableOverpayment_ReturnsValidation()
    {
        var world = new World();
        var receivable = world.SeedReceivable(2500m, new DateOnly(2026, 12, 31));

        var result = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                null, receivable.Id, 2501m, Payment.Cash, DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        receivable.Status.Should().Be(Receivable.Open);
        world.Payments.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task CreatePayment_UnknownReceivable_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                null, Guid.NewGuid(), 100m, Payment.Cash, DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task CreatePayment_BothSides_ReturnsFailure()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m, new DateOnly(2026, 12, 31));
        var receivable = world.SeedReceivable(2500m, new DateOnly(2026, 12, 31));

        var result = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                payable.Id, receivable.Id, 100m, Payment.Cash, DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Payments.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreatePayment_NeitherSide_ReturnsFailure()
    {
        var world = new World();

        var result = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                null, null, 100m, Payment.Cash, DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Payments.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task CreatePayment_InvalidMethod_ReturnsFailure()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m, new DateOnly(2026, 12, 31));

        var result = await world.CreatePaymentHandler().Handle(
            new CreatePaymentCommand(new CreatePaymentRequest(
                payable.Id, null, 100m, "CHEQUE", DateTimeOffset.UtcNow, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Payments.Items.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // Settlements.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateSettlement_Succeeds_StartsDraft_NoEvent()
    {
        var world = new World();

        var result = await world.CreateSettlementHandler().Handle(
            new CreateSettlementCommand(new CreateSettlementRequest(
                new DateOnly(2026, 12, 4), "BANK", 5330m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Settlement.Draft);
        result.Value.Reconciled.Should().BeFalse();
        world.Settlements.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateSettlement_ZeroAmount_ReturnsFailure()
    {
        var world = new World();

        var result = await world.CreateSettlementHandler().Handle(
            new CreateSettlementCommand(new CreateSettlementRequest(
                new DateOnly(2026, 12, 4), "BANK", 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Settlements.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task CompleteSettlement_Draft_Succeeds_EmitsSettlementCompleted()
    {
        var world = new World();
        var settlement = world.SeedSettlement(5330m);

        var result = await world.CompleteSettlementHandler().Handle(
            new CompleteSettlementCommand(settlement.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Settlement.Completed);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Settlement");
        aggregateId.Should().Be(settlement.Id);
        eventType.Should().Be(nameof(SettlementCompleted));
        var evt = (SettlementCompleted)payload;
        evt.SettlementId.Should().Be(settlement.Id);
        evt.Amount.Should().Be(5330m);
        evt.Method.Should().Be("BANK");
        evt.TenantId.Should().Be(world.TenantId);
    }

    [Fact]
    public async Task CompleteSettlement_AlreadyCompleted_ReturnsValidation()
    {
        var world = new World();
        var settlement = world.SeedSettlement(5330m);
        await world.CompleteSettlementHandler().Handle(
            new CompleteSettlementCommand(settlement.Id), CancellationToken.None);
        world.Outbox.Written.Clear();

        var result = await world.CompleteSettlementHandler().Handle(
            new CompleteSettlementCommand(settlement.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CompleteSettlement_UnknownSettlement_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CompleteSettlementHandler().Handle(
            new CompleteSettlementCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task FailSettlement_Draft_Succeeds_NoEvent()
    {
        var world = new World();
        var settlement = world.SeedSettlement(5330m);

        var result = await world.FailSettlementHandler().Handle(
            new FailSettlementCommand(settlement.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Settlement.Failed);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task FailSettlement_Completed_ReturnsValidation()
    {
        var world = new World();
        var settlement = world.SeedSettlement(5330m);
        await world.CompleteSettlementHandler().Handle(
            new CompleteSettlementCommand(settlement.Id), CancellationToken.None);

        var result = await world.FailSettlementHandler().Handle(
            new FailSettlementCommand(settlement.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        settlement.Status.Should().Be(Settlement.Completed);
    }

    [Fact]
    public async Task FailSettlement_UnknownSettlement_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.FailSettlementHandler().Handle(
            new FailSettlementCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ReconcileSettlement_Completed_Succeeds_NoEvent()
    {
        var world = new World();
        var settlement = world.SeedSettlement(5330m);
        await world.CompleteSettlementHandler().Handle(
            new CompleteSettlementCommand(settlement.Id), CancellationToken.None);
        world.Outbox.Written.Clear();

        var result = await world.ReconcileSettlementHandler().Handle(
            new ReconcileSettlementCommand(settlement.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Reconciled.Should().BeTrue();
        result.Value.Status.Should().Be(Settlement.Completed);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ReconcileSettlement_Draft_ReturnsValidation()
    {
        var world = new World();
        var settlement = world.SeedSettlement(5330m);

        var result = await world.ReconcileSettlementHandler().Handle(
            new ReconcileSettlementCommand(settlement.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        settlement.Reconciled.Should().BeFalse();
    }

    [Fact]
    public async Task ReconcileSettlement_Twice_ReturnsValidation()
    {
        var world = new World();
        var settlement = world.SeedSettlement(5330m);
        await world.CompleteSettlementHandler().Handle(
            new CompleteSettlementCommand(settlement.Id), CancellationToken.None);
        await world.ReconcileSettlementHandler().Handle(
            new ReconcileSettlementCommand(settlement.Id), CancellationToken.None);

        var result = await world.ReconcileSettlementHandler().Handle(
            new ReconcileSettlementCommand(settlement.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        settlement.Reconciled.Should().BeTrue();
    }

    [Fact]
    public async Task ReconcileSettlement_UnknownSettlement_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ReconcileSettlementHandler().Handle(
            new ReconcileSettlementCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Bank accounts.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateBankAccount_Succeeds_EmitsBankAccountCreated_WithRealId()
    {
        var world = new World();

        var result = await world.CreateBankAccountHandler().Handle(
            new CreateBankAccountCommand(new CreateBankAccountRequest(
                "HDFC Bank", "****1234", "HDFC0001234")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.BankName.Should().Be("HDFC Bank");
        result.Value.Status.Should().Be(BankAccount.Active);
        world.BankAccounts.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("BankAccount");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(BankAccountCreated));
        var evt = (BankAccountCreated)payload;
        evt.BankAccountId.Should().Be(result.Value.Id);
        evt.BankName.Should().Be("HDFC Bank");
        evt.AccountNumberMasked.Should().Be("****1234");
        evt.TenantId.Should().Be(world.TenantId);
    }

    [Fact]
    public async Task CreateBankAccount_EmptyBankName_ReturnsFailure()
    {
        var world = new World();

        var result = await world.CreateBankAccountHandler().Handle(
            new CreateBankAccountCommand(new CreateBankAccountRequest(
                "", "****1234", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.BankAccounts.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateBankAccount_Succeeds_NoEvent()
    {
        var world = new World();
        var account = world.SeedBankAccount();

        var result = await world.UpdateBankAccountHandler().Handle(
            new UpdateBankAccountCommand(account.Id,
                new UpdateBankAccountRequest("SBI", "****5678", null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.BankName.Should().Be("SBI");
        result.Value.AccountNumberMasked.Should().Be("****5678");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateBankAccount_UnknownAccount_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateBankAccountHandler().Handle(
            new UpdateBankAccountCommand(Guid.NewGuid(),
                new UpdateBankAccountRequest("SBI", "****5678", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteBankAccount_Succeeds_Unguarded()
    {
        var world = new World();
        var account = world.SeedBankAccount();

        var result = await world.DeleteBankAccountHandler().Handle(
            new DeleteBankAccountCommand(account.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.BankAccounts.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteBankAccount_UnknownAccount_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteBankAccountHandler().Handle(
            new DeleteBankAccountCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ActivateBankAccount_FromInactive_Succeeds_NoEvent()
    {
        var world = new World();
        var account = world.SeedBankAccount();
        await world.DeactivateBankAccountHandler().Handle(
            new DeactivateBankAccountCommand(account.Id), CancellationToken.None);

        var result = await world.ActivateBankAccountHandler().Handle(
            new ActivateBankAccountCommand(account.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(BankAccount.Active);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ActivateBankAccount_WhenActive_ReturnsValidation()
    {
        var world = new World();
        var account = world.SeedBankAccount();

        var result = await world.ActivateBankAccountHandler().Handle(
            new ActivateBankAccountCommand(account.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DeactivateBankAccount_FromActive_Succeeds_NoEvent()
    {
        var world = new World();
        var account = world.SeedBankAccount();

        var result = await world.DeactivateBankAccountHandler().Handle(
            new DeactivateBankAccountCommand(account.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(BankAccount.Inactive);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeactivateBankAccount_WhenInactive_ReturnsValidation()
    {
        var world = new World();
        var account = world.SeedBankAccount();
        await world.DeactivateBankAccountHandler().Handle(
            new DeactivateBankAccountCommand(account.Id), CancellationToken.None);

        var result = await world.DeactivateBankAccountHandler().Handle(
            new DeactivateBankAccountCommand(account.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    // ------------------------------------------------------------------
    // Budgets.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateBudget_Succeeds_StartsDraft_NoEvent()
    {
        var world = new World();

        var result = await world.CreateBudgetHandler().Handle(
            new CreateBudgetCommand(new CreateBudgetRequest("FY26", "PROCUREMENT", 100000m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.FiscalYear.Should().Be("FY26");
        result.Value.Module.Should().Be("PROCUREMENT");
        result.Value.Status.Should().Be(Budget.Draft);
        world.Budgets.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateBudget_ZeroAmount_ReturnsFailure()
    {
        var world = new World();

        var result = await world.CreateBudgetHandler().Handle(
            new CreateBudgetCommand(new CreateBudgetRequest("FY26", "PROCUREMENT", 0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Budgets.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateBudget_Draft_Succeeds_NoEvent()
    {
        var world = new World();
        var budget = world.SeedBudget();

        var result = await world.UpdateBudgetHandler().Handle(
            new UpdateBudgetCommand(budget.Id,
                new UpdateBudgetRequest("FY27", "INVENTORY", 200000m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.FiscalYear.Should().Be("FY27");
        result.Value.Amount.Should().Be(200000m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateBudget_Approved_ReturnsValidation()
    {
        var world = new World();
        var budget = world.SeedBudget();
        await world.ApproveBudgetHandler().Handle(
            new ApproveBudgetCommand(budget.Id), CancellationToken.None);

        var result = await world.UpdateBudgetHandler().Handle(
            new UpdateBudgetCommand(budget.Id,
                new UpdateBudgetRequest("FY27", "INVENTORY", 200000m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        budget.FiscalYear.Should().Be("FY26");
    }

    [Fact]
    public async Task UpdateBudget_UnknownBudget_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateBudgetHandler().Handle(
            new UpdateBudgetCommand(Guid.NewGuid(),
                new UpdateBudgetRequest("FY27", "INVENTORY", 200000m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteBudget_Draft_Succeeds()
    {
        var world = new World();
        var budget = world.SeedBudget();

        var result = await world.DeleteBudgetHandler().Handle(
            new DeleteBudgetCommand(budget.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Budgets.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteBudget_Approved_ReturnsValidation()
    {
        var world = new World();
        var budget = world.SeedBudget();
        await world.ApproveBudgetHandler().Handle(
            new ApproveBudgetCommand(budget.Id), CancellationToken.None);

        var result = await world.DeleteBudgetHandler().Handle(
            new DeleteBudgetCommand(budget.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Budgets.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteBudget_UnknownBudget_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteBudgetHandler().Handle(
            new DeleteBudgetCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ApproveBudget_Draft_Succeeds_EmitsBudgetApproved()
    {
        var world = new World();
        var budget = world.SeedBudget();

        var result = await world.ApproveBudgetHandler().Handle(
            new ApproveBudgetCommand(budget.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Budget.Approved);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Budget");
        aggregateId.Should().Be(budget.Id);
        eventType.Should().Be(nameof(BudgetApproved));
        var evt = (BudgetApproved)payload;
        evt.BudgetId.Should().Be(budget.Id);
        evt.FiscalYear.Should().Be("FY26");
        evt.Module.Should().Be("PROCUREMENT");
        evt.Amount.Should().Be(100000m);
        evt.TenantId.Should().Be(world.TenantId);
    }

    [Fact]
    public async Task ApproveBudget_Twice_ReturnsValidation()
    {
        var world = new World();
        var budget = world.SeedBudget();
        await world.ApproveBudgetHandler().Handle(
            new ApproveBudgetCommand(budget.Id), CancellationToken.None);
        world.Outbox.Written.Clear();

        var result = await world.ApproveBudgetHandler().Handle(
            new ApproveBudgetCommand(budget.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ApproveBudget_UnknownBudget_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ApproveBudgetHandler().Handle(
            new ApproveBudgetCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task GetGlAccountById_Found_AndNotFound()
    {
        var world = new World();
        var account = world.SeedGlAccount("1000");

        var found = await world.GetGlAccountByIdHandler().Handle(
            new GetGlAccountByIdQuery(account.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Code.Should().Be("1000");

        var unknown = await world.GetGlAccountByIdHandler().Handle(
            new GetGlAccountByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListGlAccounts_FiltersByStatus_AccountType_Parent_AndPages()
    {
        var world = new World();
        var parent = world.SeedGlAccount("1000", GlAccount.Asset);
        var child = world.SeedGlAccount("1100", GlAccount.Asset, parent.Id);
        var revenue = world.SeedGlAccount("4000", GlAccount.Revenue);
        await world.DeactivateGlAccountHandler().Handle(
            new DeactivateGlAccountCommand(revenue.Id), CancellationToken.None);

        var byStatus = await world.ListGlAccountsHandler().Handle(
            new ListGlAccountsQuery(new PaginationParams(1, 20), GlAccount.Inactive, null, null),
            CancellationToken.None);
        byStatus.IsSuccess.Should().BeTrue();
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(revenue.Id);

        var byType = await world.ListGlAccountsHandler().Handle(
            new ListGlAccountsQuery(new PaginationParams(1, 20), null, GlAccount.Revenue, null),
            CancellationToken.None);
        byType.Value!.Total.Should().Be(1);
        byType.Value.Items[0].Id.Should().Be(revenue.Id);

        var byParent = await world.ListGlAccountsHandler().Handle(
            new ListGlAccountsQuery(new PaginationParams(1, 20), null, null, parent.Id),
            CancellationToken.None);
        byParent.Value!.Total.Should().Be(1);
        byParent.Value.Items[0].Id.Should().Be(child.Id);

        var page1 = await world.ListGlAccountsHandler().Handle(
            new ListGlAccountsQuery(new PaginationParams(1, 2), null, null, null),
            CancellationToken.None);
        page1.Value!.Total.Should().Be(3);
        page1.Value.Items.Should().HaveCount(2);

        var page2 = await world.ListGlAccountsHandler().Handle(
            new ListGlAccountsQuery(new PaginationParams(2, 2), null, null, null),
            CancellationToken.None);
        page2.Value!.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task GetJournalEntryById_Found_AndNotFound()
    {
        var world = new World();
        var entry = world.SeedJournalEntry("JE-1");

        var found = await world.GetJournalEntryByIdHandler().Handle(
            new GetJournalEntryByIdQuery(entry.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.EntryNumber.Should().Be("JE-1");

        var unknown = await world.GetJournalEntryByIdHandler().Handle(
            new GetJournalEntryByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListJournalEntries_FiltersByStatus_SourceType_SourceId()
    {
        var world = new World();
        var sourceId = Guid.NewGuid();
        var draft = world.SeedJournalEntry("JE-1", sourceId: sourceId);
        var posted = world.SeedJournalEntry("JE-2", sourceType: "POS_SALE", sourceId: sourceId);
        var account = world.SeedGlAccount("1000");
        world.SeedJournalLine(posted.Id, account.Id, 100m, 0m);
        world.SeedJournalLine(posted.Id, account.Id, 0m, 100m);
        await world.PostJournalEntryHandler().Handle(
            new PostJournalEntryCommand(posted.Id), CancellationToken.None);

        var byStatus = await world.ListJournalEntriesHandler().Handle(
            new ListJournalEntriesQuery(new PaginationParams(1, 20),
                JournalEntry.Posted, null, null),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(posted.Id);

        var bySourceType = await world.ListJournalEntriesHandler().Handle(
            new ListJournalEntriesQuery(new PaginationParams(1, 20),
                null, "POS_SALE", null),
            CancellationToken.None);
        bySourceType.Value!.Total.Should().Be(1);
        bySourceType.Value.Items[0].Id.Should().Be(posted.Id);

        var bySourceId = await world.ListJournalEntriesHandler().Handle(
            new ListJournalEntriesQuery(new PaginationParams(1, 20),
                null, null, sourceId),
            CancellationToken.None);
        bySourceId.Value!.Total.Should().Be(2);

        var all = await world.ListJournalEntriesHandler().Handle(
            new ListJournalEntriesQuery(new PaginationParams(1, 20), null, null, null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(2);
        _ = draft;
    }

    [Fact]
    public async Task ListJournalLines_UnknownEntry_ReturnsNotFound_AndListsLinesOfEntry()
    {
        var world = new World();
        var entry1 = world.SeedJournalEntry("JE-1");
        var entry2 = world.SeedJournalEntry("JE-2");
        var account = world.SeedGlAccount("1000");
        var line1 = world.SeedJournalLine(entry1.Id, account.Id, 100m, 0m);
        world.SeedJournalLine(entry1.Id, account.Id, 0m, 100m);
        world.SeedJournalLine(entry2.Id, account.Id, 50m, 0m);

        var lines = await world.ListJournalLinesHandler().Handle(
            new ListJournalLinesQuery(entry1.Id, new PaginationParams(1, 20)),
            CancellationToken.None);
        lines.IsSuccess.Should().BeTrue();
        lines.Value!.Total.Should().Be(2);
        lines.Value.Items.Should().Contain(i => i.Id == line1.Id);

        var unknown = await world.ListJournalLinesHandler().Handle(
            new ListJournalLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20)),
            CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task GetPayableById_Found_AndNotFound()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m, new DateOnly(2026, 12, 31));

        var found = await world.GetPayableByIdHandler().Handle(
            new GetPayableByIdQuery(payable.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Amount.Should().Be(1780m);

        var unknown = await world.GetPayableByIdHandler().Handle(
            new GetPayableByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListPayables_FiltersByStatus_AndSupplier()
    {
        var world = new World();
        var supplierId = Guid.NewGuid();
        var open = world.SeedPayable(100m, new DateOnly(2026, 12, 31), supplierId);
        var partial = world.SeedPayable(200m, new DateOnly(2026, 12, 31), supplierId);
        partial.ApplyPayment(50m);
        world.SeedPayable(300m, new DateOnly(2026, 12, 31));

        var byStatus = await world.ListPayablesHandler().Handle(
            new ListPayablesQuery(new PaginationParams(1, 20), Payable.Partial, null),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(partial.Id);

        var bySupplier = await world.ListPayablesHandler().Handle(
            new ListPayablesQuery(new PaginationParams(1, 20), null, supplierId),
            CancellationToken.None);
        bySupplier.Value!.Total.Should().Be(2);

        var all = await world.ListPayablesHandler().Handle(
            new ListPayablesQuery(new PaginationParams(1, 20), null, null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(3);
        _ = open;
    }

    [Fact]
    public async Task GetReceivableById_Found_AndNotFound()
    {
        var world = new World();
        var receivable = world.SeedReceivable(2500m, new DateOnly(2026, 12, 31));

        var found = await world.GetReceivableByIdHandler().Handle(
            new GetReceivableByIdQuery(receivable.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Amount.Should().Be(2500m);

        var unknown = await world.GetReceivableByIdHandler().Handle(
            new GetReceivableByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListReceivables_FiltersByStatus_Customer_Order()
    {
        var world = new World();
        var customerId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var open = world.SeedReceivable(100m, new DateOnly(2026, 12, 31), customerId, orderId);
        var partial = world.SeedReceivable(200m, new DateOnly(2026, 12, 31), customerId, null);
        partial.ApplyPayment(50m);
        world.SeedReceivable(300m, new DateOnly(2026, 12, 31));

        var byStatus = await world.ListReceivablesHandler().Handle(
            new ListReceivablesQuery(new PaginationParams(1, 20), Receivable.Partial, null, null),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(partial.Id);

        var byCustomer = await world.ListReceivablesHandler().Handle(
            new ListReceivablesQuery(new PaginationParams(1, 20), null, customerId, null),
            CancellationToken.None);
        byCustomer.Value!.Total.Should().Be(2);

        var byOrder = await world.ListReceivablesHandler().Handle(
            new ListReceivablesQuery(new PaginationParams(1, 20), null, null, orderId),
            CancellationToken.None);
        byOrder.Value!.Total.Should().Be(1);
        byOrder.Value.Items[0].Id.Should().Be(open.Id);
    }

    [Fact]
    public async Task GetPaymentById_Found_AndNotFound()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m, new DateOnly(2026, 12, 31));
        var payment = world.SeedPayment(payable.Id, null, 1000m);

        var found = await world.GetPaymentByIdHandler().Handle(
            new GetPaymentByIdQuery(payment.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Amount.Should().Be(1000m);

        var unknown = await world.GetPaymentByIdHandler().Handle(
            new GetPaymentByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListPayments_FiltersByPayable_AndReceivable()
    {
        var world = new World();
        var payable = world.SeedPayable(1780m, new DateOnly(2026, 12, 31));
        var receivable = world.SeedReceivable(2500m, new DateOnly(2026, 12, 31));
        var payPayment = world.SeedPayment(payable.Id, null, 1000m);
        var recPayment = world.SeedPayment(null, receivable.Id, 500m);

        var byPayable = await world.ListPaymentsHandler().Handle(
            new ListPaymentsQuery(new PaginationParams(1, 20), payable.Id, null),
            CancellationToken.None);
        byPayable.Value!.Total.Should().Be(1);
        byPayable.Value.Items[0].Id.Should().Be(payPayment.Id);

        var byReceivable = await world.ListPaymentsHandler().Handle(
            new ListPaymentsQuery(new PaginationParams(1, 20), null, receivable.Id),
            CancellationToken.None);
        byReceivable.Value!.Total.Should().Be(1);
        byReceivable.Value.Items[0].Id.Should().Be(recPayment.Id);

        var all = await world.ListPaymentsHandler().Handle(
            new ListPaymentsQuery(new PaginationParams(1, 20), null, null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(2);
    }

    [Fact]
    public async Task GetSettlementById_Found_AndNotFound()
    {
        var world = new World();
        var settlement = world.SeedSettlement(5330m);

        var found = await world.GetSettlementByIdHandler().Handle(
            new GetSettlementByIdQuery(settlement.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Amount.Should().Be(5330m);

        var unknown = await world.GetSettlementByIdHandler().Handle(
            new GetSettlementByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListSettlements_FiltersByStatus_Method_Reconciled()
    {
        var world = new World();
        var completed = world.SeedSettlement(5330m, "BANK");
        completed.Complete();
        completed.MarkReconciled();
        var draft = world.SeedSettlement(1000m, "CASH");
        var failed = world.SeedSettlement(2000m, "BANK");
        failed.Fail();

        var byStatus = await world.ListSettlementsHandler().Handle(
            new ListSettlementsQuery(new PaginationParams(1, 20), Settlement.Completed, null, null),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(completed.Id);

        var byMethod = await world.ListSettlementsHandler().Handle(
            new ListSettlementsQuery(new PaginationParams(1, 20), null, "CASH", null),
            CancellationToken.None);
        byMethod.Value!.Total.Should().Be(1);
        byMethod.Value.Items[0].Id.Should().Be(draft.Id);

        var byReconciled = await world.ListSettlementsHandler().Handle(
            new ListSettlementsQuery(new PaginationParams(1, 20), null, null, true),
            CancellationToken.None);
        byReconciled.Value!.Total.Should().Be(1);
        byReconciled.Value.Items[0].Id.Should().Be(completed.Id);

        var notReconciled = await world.ListSettlementsHandler().Handle(
            new ListSettlementsQuery(new PaginationParams(1, 20), null, null, false),
            CancellationToken.None);
        notReconciled.Value!.Total.Should().Be(2);
        _ = failed;
    }

    [Fact]
    public async Task GetBankAccountById_Found_AndNotFound()
    {
        var world = new World();
        var account = world.SeedBankAccount();

        var found = await world.GetBankAccountByIdHandler().Handle(
            new GetBankAccountByIdQuery(account.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.BankName.Should().Be("HDFC Bank");

        var unknown = await world.GetBankAccountByIdHandler().Handle(
            new GetBankAccountByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListBankAccounts_FiltersByStatus_AndPages()
    {
        var world = new World();
        var active = world.SeedBankAccount("HDFC Bank", "****1234");
        var inactive = world.SeedBankAccount("SBI", "****5678");
        inactive.Deactivate();

        var byStatus = await world.ListBankAccountsHandler().Handle(
            new ListBankAccountsQuery(new PaginationParams(1, 20), BankAccount.Inactive),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(inactive.Id);

        var all = await world.ListBankAccountsHandler().Handle(
            new ListBankAccountsQuery(new PaginationParams(1, 20), null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(2);
        _ = active;
    }

    [Fact]
    public async Task GetBudgetById_Found_AndNotFound()
    {
        var world = new World();
        var budget = world.SeedBudget();

        var found = await world.GetBudgetByIdHandler().Handle(
            new GetBudgetByIdQuery(budget.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.FiscalYear.Should().Be("FY26");

        var unknown = await world.GetBudgetByIdHandler().Handle(
            new GetBudgetByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListBudgets_FiltersByFiscalYear_Module_Status()
    {
        var world = new World();
        var fy26Proc = world.SeedBudget("FY26", "PROCUREMENT", 100000m);
        world.SeedBudget("FY26", "INVENTORY", 50000m);
        var approved = world.SeedBudget("FY27", "PROCUREMENT", 120000m);
        approved.Approve();

        var byYear = await world.ListBudgetsHandler().Handle(
            new ListBudgetsQuery(new PaginationParams(1, 20), "FY26", null, null),
            CancellationToken.None);
        byYear.Value!.Total.Should().Be(2);

        var byModule = await world.ListBudgetsHandler().Handle(
            new ListBudgetsQuery(new PaginationParams(1, 20), null, "PROCUREMENT", null),
            CancellationToken.None);
        byModule.Value!.Total.Should().Be(2);

        var byStatus = await world.ListBudgetsHandler().Handle(
            new ListBudgetsQuery(new PaginationParams(1, 20), null, null, Budget.Approved),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(approved.Id);

        var combined = await world.ListBudgetsHandler().Handle(
            new ListBudgetsQuery(new PaginationParams(1, 20), "FY26", "PROCUREMENT", null),
            CancellationToken.None);
        combined.Value!.Total.Should().Be(1);
        combined.Value.Items[0].Id.Should().Be(fy26Proc.Id);
    }

    // ------------------------------------------------------------------
    // World.
    // ------------------------------------------------------------------

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; }

        public FakeGlAccountRepository GlAccounts { get; }
        public FakeJournalEntryRepository Entries { get; }
        public FakeJournalLineRepository Lines { get; }
        public FakePayableRepository Payables { get; }
        public FakeReceivableRepository Receivables { get; }
        public FakePaymentRepository Payments { get; }
        public FakeSettlementRepository Settlements { get; }
        public FakeBankAccountRepository BankAccounts { get; }
        public FakeBudgetRepository Budgets { get; }

        public World()
        {
            GlAccounts = new FakeGlAccountRepository(Db.GlAccounts);
            Entries = new FakeJournalEntryRepository(Db.Entries);
            Lines = new FakeJournalLineRepository(Db.Lines);
            Payables = new FakePayableRepository(Db.Payables);
            Receivables = new FakeReceivableRepository(Db.Receivables);
            Payments = new FakePaymentRepository(Db.Payments);
            Settlements = new FakeSettlementRepository(Db.Settlements);
            BankAccounts = new FakeBankAccountRepository(Db.BankAccounts);
            Budgets = new FakeBudgetRepository(Db.Budgets);
            Uow = new FakeUnitOfWork();
            Uow.RegisterFlush(GlAccounts.Flush);
            Uow.RegisterFlush(Entries.Flush);
            Uow.RegisterFlush(Lines.Flush);
            Uow.RegisterFlush(Payables.Flush);
            Uow.RegisterFlush(Receivables.Flush);
            Uow.RegisterFlush(Payments.Flush);
            Uow.RegisterFlush(Settlements.Flush);
            Uow.RegisterFlush(BankAccounts.Flush);
            Uow.RegisterFlush(Budgets.Flush);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- handler factories -------------------------------------------

        public CreateGlAccountCommandHandler CreateGlAccountHandler() =>
            new(GlAccounts, Uow, Outbox, Tenant);
        public UpdateGlAccountCommandHandler UpdateGlAccountHandler() =>
            new(GlAccounts, Uow);
        public DeleteGlAccountCommandHandler DeleteGlAccountHandler() =>
            new(GlAccounts, Lines, Uow);
        public ActivateGlAccountCommandHandler ActivateGlAccountHandler() =>
            new(GlAccounts, Uow);
        public DeactivateGlAccountCommandHandler DeactivateGlAccountHandler() =>
            new(GlAccounts, Uow);

        public CreateJournalEntryCommandHandler CreateJournalEntryHandler() =>
            new(Entries, Uow);
        public UpdateJournalEntryCommandHandler UpdateJournalEntryHandler() =>
            new(Entries, Uow);
        public DeleteJournalEntryCommandHandler DeleteJournalEntryHandler() =>
            new(Entries, Lines, Uow);
        public AddJournalLineCommandHandler AddJournalLineHandler() =>
            new(Entries, Lines, GlAccounts, Uow);
        public RemoveJournalLineCommandHandler RemoveJournalLineHandler() =>
            new(Entries, Lines, Uow);
        public PostJournalEntryCommandHandler PostJournalEntryHandler() =>
            new(Entries, Lines, Uow, Outbox, Tenant);
        public ReverseJournalEntryCommandHandler ReverseJournalEntryHandler() =>
            new(Entries, Uow, Outbox, Tenant);

        public CreatePayableCommandHandler CreatePayableHandler() =>
            new(Payables, Uow, Outbox, Tenant);
        public UpdatePayableCommandHandler UpdatePayableHandler() =>
            new(Payables, Uow);
        public MarkOverduePayablesCommandHandler MarkOverduePayablesHandler() =>
            new(Payables, Uow);

        public CreateReceivableCommandHandler CreateReceivableHandler() =>
            new(Receivables, Uow, Outbox, Tenant);
        public UpdateReceivableCommandHandler UpdateReceivableHandler() =>
            new(Receivables, Uow);
        public MarkOverdueReceivablesCommandHandler MarkOverdueReceivablesHandler() =>
            new(Receivables, Uow);

        public CreatePaymentCommandHandler CreatePaymentHandler() =>
            new(Payments, Payables, Receivables, Uow, Outbox, Tenant);

        public CreateSettlementCommandHandler CreateSettlementHandler() =>
            new(Settlements, Uow);
        public CompleteSettlementCommandHandler CompleteSettlementHandler() =>
            new(Settlements, Uow, Outbox, Tenant);
        public FailSettlementCommandHandler FailSettlementHandler() =>
            new(Settlements, Uow);
        public ReconcileSettlementCommandHandler ReconcileSettlementHandler() =>
            new(Settlements, Uow);

        public CreateBankAccountCommandHandler CreateBankAccountHandler() =>
            new(BankAccounts, Uow, Outbox, Tenant);
        public UpdateBankAccountCommandHandler UpdateBankAccountHandler() =>
            new(BankAccounts, Uow);
        public DeleteBankAccountCommandHandler DeleteBankAccountHandler() =>
            new(BankAccounts, Uow);
        public ActivateBankAccountCommandHandler ActivateBankAccountHandler() =>
            new(BankAccounts, Uow);
        public DeactivateBankAccountCommandHandler DeactivateBankAccountHandler() =>
            new(BankAccounts, Uow);

        public CreateBudgetCommandHandler CreateBudgetHandler() =>
            new(Budgets, Uow);
        public UpdateBudgetCommandHandler UpdateBudgetHandler() =>
            new(Budgets, Uow);
        public DeleteBudgetCommandHandler DeleteBudgetHandler() =>
            new(Budgets, Uow);
        public ApproveBudgetCommandHandler ApproveBudgetHandler() =>
            new(Budgets, Uow, Outbox, Tenant);

        public GetGlAccountByIdQueryHandler GetGlAccountByIdHandler() => new(GlAccounts);
        public ListGlAccountsQueryHandler ListGlAccountsHandler() => new(GlAccounts);
        public GetJournalEntryByIdQueryHandler GetJournalEntryByIdHandler() => new(Entries);
        public ListJournalEntriesQueryHandler ListJournalEntriesHandler() => new(Entries);
        public ListJournalLinesQueryHandler ListJournalLinesHandler() => new(Entries, Lines);
        public GetPayableByIdQueryHandler GetPayableByIdHandler() => new(Payables);
        public ListPayablesQueryHandler ListPayablesHandler() => new(Payables);
        public GetReceivableByIdQueryHandler GetReceivableByIdHandler() => new(Receivables);
        public ListReceivablesQueryHandler ListReceivablesHandler() => new(Receivables);
        public GetPaymentByIdQueryHandler GetPaymentByIdHandler() => new(Payments);
        public ListPaymentsQueryHandler ListPaymentsHandler() => new(Payments);
        public GetSettlementByIdQueryHandler GetSettlementByIdHandler() => new(Settlements);
        public ListSettlementsQueryHandler ListSettlementsHandler() => new(Settlements);
        public GetBankAccountByIdQueryHandler GetBankAccountByIdHandler() => new(BankAccounts);
        public ListBankAccountsQueryHandler ListBankAccountsHandler() => new(BankAccounts);
        public GetBudgetByIdQueryHandler GetBudgetByIdHandler() => new(Budgets);
        public ListBudgetsQueryHandler ListBudgetsHandler() => new(Budgets);

        // -- seeds ---------------------------------------------------------

        public GlAccount SeedGlAccount(string code,
            string accountType = GlAccount.Asset, Guid? parentId = null)
        {
            var account = GlAccount.Create(code, "Cash", accountType, parentId).Value!;
            GlAccounts.Seed(account);
            return account;
        }

        public JournalEntry SeedJournalEntry(string entryNumber,
            string sourceType = "MANUAL", Guid? sourceId = null,
            string? idempotencyKey = null)
        {
            var entry = JournalEntry.Create(entryNumber, new DateOnly(2026, 12, 4),
                sourceType, sourceId ?? Guid.NewGuid(), null, idempotencyKey).Value!;
            Entries.Seed(entry);
            return entry;
        }

        public JournalLine SeedJournalLine(Guid journalEntryId, Guid glAccountId,
            decimal debit, decimal credit)
        {
            var line = JournalLine.Create(journalEntryId, glAccountId, debit, credit).Value!;
            Lines.Seed(line);
            return line;
        }

        public Payable SeedPayable(decimal amount, DateOnly dueDate, Guid? supplierId = null)
        {
            var payable = Payable.Create(supplierId ?? Guid.NewGuid(), Guid.NewGuid(),
                amount, dueDate).Value!;
            Payables.Seed(payable);
            return payable;
        }

        public Receivable SeedReceivable(decimal amount, DateOnly dueDate,
            Guid? b2bCustomerId = null, Guid? orderId = null)
        {
            var receivable = Receivable.Create(b2bCustomerId, orderId, amount, dueDate).Value!;
            Receivables.Seed(receivable);
            return receivable;
        }

        public Payment SeedPayment(Guid? payableId, Guid? receivableId, decimal amount,
            string method = Payment.Cash)
        {
            var payment = Payment.Create(payableId, receivableId, amount, method,
                DateTimeOffset.UtcNow, null).Value!;
            Payments.Seed(payment);
            return payment;
        }

        public Settlement SeedSettlement(decimal amount, string method = "BANK")
        {
            var settlement = Settlement.Create(new DateOnly(2026, 12, 4), method, amount).Value!;
            Settlements.Seed(settlement);
            return settlement;
        }

        public BankAccount SeedBankAccount(string bankName = "HDFC Bank",
            string accountNumberMasked = "****1234")
        {
            var account = BankAccount.Create(bankName, accountNumberMasked, "HDFC0001234").Value!;
            BankAccounts.Seed(account);
            return account;
        }

        public Budget SeedBudget(string fiscalYear = "FY26", string module = "PROCUREMENT",
            decimal amount = 100000m)
        {
            var budget = Budget.Create(fiscalYear, module, amount).Value!;
            Budgets.Seed(budget);
            return budget;
        }
    }
}

/// <summary>
/// The shared in-memory store behind the fake repositories: one list per
/// aggregate, so cross-aggregate lookups see the same rows the test seeded,
/// exactly like one DbContext would.
/// </summary>
internal sealed class FakeDatabase
{
    public List<GlAccount> GlAccounts { get; } = new();
    public List<JournalEntry> Entries { get; } = new();
    public List<JournalLine> Lines { get; } = new();
    public List<Payable> Payables { get; } = new();
    public List<Receivable> Receivables { get; } = new();
    public List<Payment> Payments { get; } = new();
    public List<Settlement> Settlements { get; } = new();
    public List<BankAccount> BankAccounts { get; } = new();
    public List<Budget> Budgets { get; } = new();
}

/// <summary>
/// Generic in-memory stand-in for <see cref="IRepository{T}"/>.
/// Mirrors the EF behaviour the handlers rely on: Add assigns a Guid id when
/// the entity has none yet (EF Core generates Guid keys on Add), ListAsync
/// filters, orders deterministically (CreatedAt, then Id) and pages.
/// TenantId is NOT stamped here — the DbContext owns stamping in production.
///
/// One deliberate EF behaviour is staged, not immediate: <see cref="Add"/>
/// holds the entity in a pending list until <see cref="Flush"/> (called by
/// the fake unit of work's SaveChangesAsync), because EF Core queries do
/// not see entities added but not yet saved. <see cref="Remove"/> takes
/// effect immediately (EF Core queries exclude Deleted entities), and
/// <see cref="Seed"/> bypasses staging for test seeds.
/// </summary>
internal class InMemoryRepository<T> : IRepository<T> where T : class
{
    private readonly List<T> _store;
    private readonly List<T> _pending = new();

    public InMemoryRepository() : this(new List<T>())
    {
    }

    public InMemoryRepository(List<T> store)
    {
        _store = store;
    }

    public IReadOnlyList<T> Items => _store;

    public void Seed(T entity)
    {
        _store.Add(entity);
    }

    public void Flush()
    {
        foreach (var entity in _pending)
        {
            _store.Add(entity);
        }

        _pending.Clear();
    }

    public Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var found = _store.FirstOrDefault(e => ReadId(e) == id);
        return Task.FromResult(found);
    }

    public Task<bool> ExistsAsync(
        Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        return Task.FromResult(_store.Any(predicate.Compile()));
    }

    public Task<PagedResult<T>> ListAsync(
        Expression<Func<T, bool>>? predicate, PaginationParams paging,
        CancellationToken ct = default)
    {
        IEnumerable<T> query = _store;
        if (predicate is not null)
        {
            var compiled = predicate.Compile();
            query = query.Where(compiled);
        }

        var ordered = query
            .OrderBy(ReadCreatedAt)
            .ThenBy(ReadId)
            .ToList();
        var page = paging.NormalizedPage;
        var pageSize = paging.NormalizedPageSize;
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new PagedResult<T>(items, page, pageSize, ordered.Count));
    }

    public void Add(T entity)
    {
        if (ReadId(entity) == Guid.Empty)
        {
            WriteId(entity, Guid.NewGuid());
        }

        _pending.Add(entity);
    }

    public void Remove(T entity)
    {
        _store.Remove(entity);
        _pending.Remove(entity);
    }

    private static Guid ReadId(T entity)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name} has no Id property.");
        return (Guid)prop.GetValue(entity)!;
    }

    private static void WriteId(T entity, Guid id)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        var setter = prop.GetSetMethod(nonPublic: true)
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        setter.Invoke(entity, new object[] { id });
    }

    private static DateTimeOffset ReadCreatedAt(T entity)
    {
        var prop = typeof(T).GetProperty("CreatedAt");
        return prop is null ? DateTimeOffset.MinValue : (DateTimeOffset)prop.GetValue(entity)!;
    }
}

/// <summary>
/// One fake per aggregate interface: the aggregate interfaces are empty
/// extensions of IRepository&lt;T&gt;, so each fake is just the generic
/// in-memory repository typed to that aggregate's interface — except
/// IGlAccountRepository, which adds GetByCodeAsync, implemented by scanning
/// the same in-memory store.
/// </summary>
internal sealed class FakeGlAccountRepository : InMemoryRepository<GlAccount>,
    IGlAccountRepository
{
    public FakeGlAccountRepository(List<GlAccount> store) : base(store)
    {
    }

    public Task<GlAccount?> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        return Task.FromResult(Items.FirstOrDefault(a => a.Code == code));
    }
}

internal sealed class FakeJournalEntryRepository : InMemoryRepository<JournalEntry>,
    IJournalEntryRepository
{
    public FakeJournalEntryRepository(List<JournalEntry> store) : base(store)
    {
    }
}

internal sealed class FakeJournalLineRepository : InMemoryRepository<JournalLine>,
    IJournalLineRepository
{
    public FakeJournalLineRepository(List<JournalLine> store) : base(store)
    {
    }
}

internal sealed class FakePayableRepository : InMemoryRepository<Payable>,
    IPayableRepository
{
    public FakePayableRepository(List<Payable> store) : base(store)
    {
    }
}

internal sealed class FakeReceivableRepository : InMemoryRepository<Receivable>,
    IReceivableRepository
{
    public FakeReceivableRepository(List<Receivable> store) : base(store)
    {
    }
}

internal sealed class FakePaymentRepository : InMemoryRepository<Payment>,
    IPaymentRepository
{
    public FakePaymentRepository(List<Payment> store) : base(store)
    {
    }
}

internal sealed class FakeSettlementRepository : InMemoryRepository<Settlement>,
    ISettlementRepository
{
    public FakeSettlementRepository(List<Settlement> store) : base(store)
    {
    }
}

internal sealed class FakeBankAccountRepository : InMemoryRepository<BankAccount>,
    IBankAccountRepository
{
    public FakeBankAccountRepository(List<BankAccount> store) : base(store)
    {
    }
}

internal sealed class FakeBudgetRepository : InMemoryRepository<Budget>,
    IBudgetRepository
{
    public FakeBudgetRepository(List<Budget> store) : base(store)
    {
    }
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCalls { get; private set; }

    private readonly List<Action> _flush = new();

    public void RegisterFlush(Action flush) => _flush.Add(flush);

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveChangesCalls++;
        foreach (var flush in _flush)
        {
            flush();
        }

        return Task.FromResult(1);
    }
}

internal sealed class RecordingOutboxWriter : IOutboxWriter
{
    public List<(string AggregateType, Guid AggregateId, string EventType, object Payload)> Written { get; } = new();

    public Task AddAsync(
        string aggregateType, Guid aggregateId, string eventType, object payload,
        CancellationToken ct = default)
    {
        Written.Add((aggregateType, aggregateId, eventType, payload));
        return Task.CompletedTask;
    }
}
