using Anaya.Finance.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Finance.Tests;

/// <summary>
/// Domain tests for the Finance service: every factory's validation cases,
/// the Id fix (every factory assigns a non-empty Guid; two creates give
/// distinct ids — the Catalog v1 Guid.Empty outbox bug must not recur), and
/// the lifecycles (GL account ACTIVE ⇄ INACTIVE; journal entry DRAFT →
/// POSTED → REVERSED, posted entries never edited or deleted; journal lines
/// are exactly one side, never both and never neither; payable/receivable
/// OPEN → PARTIAL → PAID by payments and OVERDUE by the sweep, amount
/// frozen once a payment has landed; a payment applies to exactly one
/// payable or one receivable; settlement DRAFT → COMPLETED/FAILED,
/// reconciled only once completed; budget DRAFT → APPROVED, frozen once
/// approved). No database needed.
/// </summary>
public sealed class DomainTests
{
    // ------------------------------------------------------------------
    // Id fix: every factory assigns a non-empty Guid, distinct per create.
    // ------------------------------------------------------------------

    [Fact]
    public void EveryFactory_AssignsNonEmptyDistinctIds()
    {
        var account1 = GlAccount.Create("1000", "Cash", GlAccount.Asset, null).Value!;
        var account2 = GlAccount.Create("2000", "Bank", GlAccount.Asset, null).Value!;
        account1.Id.Should().NotBe(Guid.Empty);
        account1.Id.Should().NotBe(account2.Id);

        var entry1 = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, null).Value!;
        var entry2 = JournalEntry.Create("JE-2", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, null).Value!;
        entry1.Id.Should().NotBe(Guid.Empty);
        entry1.Id.Should().NotBe(entry2.Id);

        var line1 = JournalLine.Create(entry1.Id, account1.Id, 100m, 0m).Value!;
        var line2 = JournalLine.Create(entry1.Id, account1.Id, 100m, 0m).Value!;
        line1.Id.Should().NotBe(Guid.Empty);
        line1.Id.Should().NotBe(line2.Id);

        var payable1 = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 100m,
            new DateOnly(2026, 12, 31)).Value!;
        var payable2 = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 100m,
            new DateOnly(2026, 12, 31)).Value!;
        payable1.Id.Should().NotBe(Guid.Empty);
        payable1.Id.Should().NotBe(payable2.Id);

        var receivable1 = Receivable.Create(Guid.NewGuid(), Guid.NewGuid(), 100m,
            new DateOnly(2026, 12, 31)).Value!;
        var receivable2 = Receivable.Create(Guid.NewGuid(), Guid.NewGuid(), 100m,
            new DateOnly(2026, 12, 31)).Value!;
        receivable1.Id.Should().NotBe(Guid.Empty);
        receivable1.Id.Should().NotBe(receivable2.Id);

        var payment1 = Payment.Create(payable1.Id, null, 100m, Payment.Cash,
            DateTimeOffset.UtcNow, null).Value!;
        var payment2 = Payment.Create(payable1.Id, null, 100m, Payment.Cash,
            DateTimeOffset.UtcNow, null).Value!;
        payment1.Id.Should().NotBe(Guid.Empty);
        payment1.Id.Should().NotBe(payment2.Id);

        var settlement1 = Settlement.Create(new DateOnly(2026, 12, 4), "BANK", 100m).Value!;
        var settlement2 = Settlement.Create(new DateOnly(2026, 12, 4), "BANK", 100m).Value!;
        settlement1.Id.Should().NotBe(Guid.Empty);
        settlement1.Id.Should().NotBe(settlement2.Id);

        var bank1 = BankAccount.Create("HDFC Bank", "****1234", "HDFC0001234").Value!;
        var bank2 = BankAccount.Create("SBI", "****5678", null).Value!;
        bank1.Id.Should().NotBe(Guid.Empty);
        bank1.Id.Should().NotBe(bank2.Id);

        var budget1 = Budget.Create("FY26", "PROCUREMENT", 100000m).Value!;
        var budget2 = Budget.Create("FY26", "PROCUREMENT", 100000m).Value!;
        budget1.Id.Should().NotBe(Guid.Empty);
        budget1.Id.Should().NotBe(budget2.Id);
    }

    // ------------------------------------------------------------------
    // GlAccount.
    // ------------------------------------------------------------------

    [Fact]
    public void GlAccount_Create_Valid_StartsActive_TrimsFields()
    {
        var account = GlAccount.Create("  1000  ", "  Cash  ", GlAccount.Asset, null).Value!;

        account.Status.Should().Be(GlAccount.Active);
        account.Code.Should().Be("1000");
        account.Name.Should().Be("Cash");
        account.AccountType.Should().Be(GlAccount.Asset);
        account.ParentId.Should().BeNull();
    }

    [Fact]
    public void GlAccount_Create_WithParent_KeepsParentId()
    {
        var parent = GlAccount.Create("1000", "Cash", GlAccount.Asset, null).Value!;
        var child = GlAccount.Create("1100", "Petty Cash", GlAccount.Asset, parent.Id).Value!;

        child.ParentId.Should().Be(parent.Id);
    }

    [Fact]
    public void GlAccount_Create_EmptyCode_Fails()
    {
        GlAccount.Create("", "Cash", GlAccount.Asset, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void GlAccount_Create_EmptyName_Fails()
    {
        GlAccount.Create("1000", "", GlAccount.Asset, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void GlAccount_Create_InvalidAccountType_Fails()
    {
        GlAccount.Create("1000", "Cash", "OTHER", null).IsFailure.Should().BeTrue();
        GlAccount.Create("1000", "Cash", "asset", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void GlAccount_Create_EachAccountType_Accepted()
    {
        GlAccount.Create("1000", "Cash", GlAccount.Asset, null).IsSuccess.Should().BeTrue();
        GlAccount.Create("2000", "Payables", GlAccount.Liability, null).IsSuccess.Should().BeTrue();
        GlAccount.Create("3000", "Capital", GlAccount.Equity, null).IsSuccess.Should().BeTrue();
        GlAccount.Create("4000", "Sales", GlAccount.Revenue, null).IsSuccess.Should().BeTrue();
        GlAccount.Create("5000", "Rent", GlAccount.Expense, null).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void GlAccount_Update_Valid_Renames_Trims_LeavesTypeAndParentUnchanged()
    {
        var parent = GlAccount.Create("1000", "Cash", GlAccount.Asset, null).Value!;
        var child = GlAccount.Create("1100", "Petty Cash", GlAccount.Asset, parent.Id).Value!;

        var updated = child.Update("  Petty Cash — Till 1  ");

        updated.IsSuccess.Should().BeTrue();
        child.Name.Should().Be("Petty Cash — Till 1");
        child.AccountType.Should().Be(GlAccount.Asset);
        child.ParentId.Should().Be(parent.Id);
        child.Code.Should().Be("1100");
    }

    [Fact]
    public void GlAccount_Update_EmptyName_Fails_AndLeavesNameUnchanged()
    {
        var account = GlAccount.Create("1000", "Cash", GlAccount.Asset, null).Value!;

        account.Update("").IsFailure.Should().BeTrue();
        account.Name.Should().Be("Cash");
    }

    [Fact]
    public void GlAccount_Activate_FromInactive_Succeeds()
    {
        var account = GlAccount.Create("1000", "Cash", GlAccount.Asset, null).Value!;
        account.Deactivate();

        var activated = account.Activate();

        activated.IsSuccess.Should().BeTrue();
        account.Status.Should().Be(GlAccount.Active);
    }

    [Fact]
    public void GlAccount_Activate_WhenActive_Fails()
    {
        var account = GlAccount.Create("1000", "Cash", GlAccount.Asset, null).Value!;

        account.Activate().IsFailure.Should().BeTrue();
        account.Status.Should().Be(GlAccount.Active);
    }

    [Fact]
    public void GlAccount_Deactivate_FromActive_Succeeds()
    {
        var account = GlAccount.Create("1000", "Cash", GlAccount.Asset, null).Value!;

        var deactivated = account.Deactivate();

        deactivated.IsSuccess.Should().BeTrue();
        account.Status.Should().Be(GlAccount.Inactive);
    }

    [Fact]
    public void GlAccount_Deactivate_WhenInactive_Fails()
    {
        var account = GlAccount.Create("1000", "Cash", GlAccount.Asset, null).Value!;
        account.Deactivate();

        account.Deactivate().IsFailure.Should().BeTrue();
        account.Status.Should().Be(GlAccount.Inactive);
    }

    // ------------------------------------------------------------------
    // JournalEntry.
    // ------------------------------------------------------------------

    [Fact]
    public void JournalEntry_Create_Valid_StartsDraft_Trims_BlankKeyBecomesNull()
    {
        var entry = JournalEntry.Create("  JE-1  ", new DateOnly(2026, 12, 4), "  MANUAL  ",
            Guid.NewGuid(), "  Day sale  ", "   ").Value!;

        entry.Status.Should().Be(JournalEntry.Draft);
        entry.EntryNumber.Should().Be("JE-1");
        entry.SourceType.Should().Be("MANUAL");
        entry.Narration.Should().Be("Day sale");
        entry.IdempotencyKey.Should().BeNull();
    }

    [Fact]
    public void JournalEntry_Create_WithIdempotencyKey_KeepsIt_Trimmed()
    {
        var entry = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, "  KEY-1  ").Value!;

        entry.IdempotencyKey.Should().Be("KEY-1");
    }

    [Fact]
    public void JournalEntry_Create_EmptyEntryNumber_Fails()
    {
        JournalEntry.Create("", new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void JournalEntry_Create_DefaultEntryDate_Fails()
    {
        JournalEntry.Create("JE-1", default, "MANUAL", Guid.NewGuid(), null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void JournalEntry_Create_EmptySourceType_Fails()
    {
        JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "", Guid.NewGuid(), null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void JournalEntry_Create_EmptySourceId_Fails()
    {
        JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL", Guid.Empty, null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void JournalEntry_Update_Draft_Succeeds()
    {
        var entry = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), "First", null).Value!;

        var updated = entry.Update("Corrected", new DateOnly(2026, 12, 5));

        updated.IsSuccess.Should().BeTrue();
        entry.Narration.Should().Be("Corrected");
        entry.EntryDate.Should().Be(new DateOnly(2026, 12, 5));
    }

    [Fact]
    public void JournalEntry_Update_DefaultEntryDate_Fails_AndLeavesDateUnchanged()
    {
        var entry = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, null).Value!;

        entry.Update("New", default).IsFailure.Should().BeTrue();
        entry.EntryDate.Should().Be(new DateOnly(2026, 12, 4));
    }

    [Fact]
    public void JournalEntry_Update_Posted_Fails()
    {
        var entry = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, null).Value!;
        entry.Post(100m, 100m);

        entry.Update("New", new DateOnly(2026, 12, 5)).IsFailure.Should().BeTrue();
        entry.Narration.Should().BeNull();
    }

    [Fact]
    public void JournalEntry_Post_BalancedPositive_Succeeds()
    {
        var entry = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, null).Value!;

        var posted = entry.Post(330m, 330m);

        posted.IsSuccess.Should().BeTrue();
        entry.Status.Should().Be(JournalEntry.Posted);
    }

    [Fact]
    public void JournalEntry_Post_Unbalanced_Fails_AndStaysDraft()
    {
        var entry = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, null).Value!;

        entry.Post(330m, 300m).IsFailure.Should().BeTrue();
        entry.Status.Should().Be(JournalEntry.Draft);
    }

    [Fact]
    public void JournalEntry_Post_ZeroTotals_Fails_AndStaysDraft()
    {
        var entry = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, null).Value!;

        entry.Post(0m, 0m).IsFailure.Should().BeTrue();
        entry.Status.Should().Be(JournalEntry.Draft);
    }

    [Fact]
    public void JournalEntry_Post_Twice_Fails()
    {
        var entry = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, null).Value!;
        entry.Post(100m, 100m);

        entry.Post(100m, 100m).IsFailure.Should().BeTrue();
        entry.Status.Should().Be(JournalEntry.Posted);
    }

    [Fact]
    public void JournalEntry_Reverse_Posted_Succeeds()
    {
        var entry = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, null).Value!;
        entry.Post(100m, 100m);

        var reversed = entry.Reverse();

        reversed.IsSuccess.Should().BeTrue();
        entry.Status.Should().Be(JournalEntry.Reversed);
    }

    [Fact]
    public void JournalEntry_Reverse_Draft_Fails()
    {
        var entry = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, null).Value!;

        entry.Reverse().IsFailure.Should().BeTrue();
        entry.Status.Should().Be(JournalEntry.Draft);
    }

    [Fact]
    public void JournalEntry_Reverse_Twice_Fails()
    {
        var entry = JournalEntry.Create("JE-1", new DateOnly(2026, 12, 4), "MANUAL",
            Guid.NewGuid(), null, null).Value!;
        entry.Post(100m, 100m);
        entry.Reverse();

        entry.Reverse().IsFailure.Should().BeTrue();
        entry.Status.Should().Be(JournalEntry.Reversed);
    }

    // ------------------------------------------------------------------
    // JournalLine.
    // ------------------------------------------------------------------

    [Fact]
    public void JournalLine_Create_DebitLine_Valid()
    {
        var line = JournalLine.Create(Guid.NewGuid(), Guid.NewGuid(), 330m, 0m).Value!;

        line.Debit.Should().Be(330m);
        line.Credit.Should().Be(0m);
    }

    [Fact]
    public void JournalLine_Create_CreditLine_Valid()
    {
        var line = JournalLine.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, 330m).Value!;

        line.Debit.Should().Be(0m);
        line.Credit.Should().Be(330m);
    }

    [Fact]
    public void JournalLine_Create_BothSides_Fails()
    {
        JournalLine.Create(Guid.NewGuid(), Guid.NewGuid(), 100m, 100m)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void JournalLine_Create_NeitherSide_Fails()
    {
        JournalLine.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, 0m)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void JournalLine_Create_NegativeDebit_Fails()
    {
        JournalLine.Create(Guid.NewGuid(), Guid.NewGuid(), -100m, 0m)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void JournalLine_Create_NegativeCredit_Fails()
    {
        JournalLine.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, -100m)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void JournalLine_Create_EmptyJournalEntryId_Fails()
    {
        JournalLine.Create(Guid.Empty, Guid.NewGuid(), 100m, 0m)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void JournalLine_Create_EmptyGlAccountId_Fails()
    {
        JournalLine.Create(Guid.NewGuid(), Guid.Empty, 100m, 0m)
            .IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Payable.
    // ------------------------------------------------------------------

    [Fact]
    public void Payable_Create_Valid_StartsOpen()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;

        payable.Status.Should().Be(Payable.Open);
        payable.Amount.Should().Be(1780m);
    }

    [Fact]
    public void Payable_Create_EmptySupplierId_Fails()
    {
        Payable.Create(Guid.Empty, Guid.NewGuid(), 100m, new DateOnly(2026, 12, 31))
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Payable_Create_EmptyInvoiceId_Fails()
    {
        Payable.Create(Guid.NewGuid(), Guid.Empty, 100m, new DateOnly(2026, 12, 31))
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Payable_Create_ZeroAmount_Fails()
    {
        Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, new DateOnly(2026, 12, 31))
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Payable_Create_NegativeAmount_Fails()
    {
        Payable.Create(Guid.NewGuid(), Guid.NewGuid(), -100m, new DateOnly(2026, 12, 31))
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Payable_Create_DefaultDueDate_Fails()
    {
        Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 100m, default)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Payable_Update_Open_Succeeds()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;

        var updated = payable.Update(1800m, new DateOnly(2027, 1, 15));

        updated.IsSuccess.Should().BeTrue();
        payable.Amount.Should().Be(1800m);
        payable.DueDate.Should().Be(new DateOnly(2027, 1, 15));
    }

    [Fact]
    public void Payable_Update_Partial_Fails_AndLeavesAmountUnchanged()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;
        payable.ApplyPayment(1000m);

        payable.Update(1800m, new DateOnly(2027, 1, 15)).IsFailure.Should().BeTrue();
        payable.Amount.Should().Be(1780m);
    }

    [Fact]
    public void Payable_Update_ZeroAmount_Fails()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;

        payable.Update(0m, new DateOnly(2027, 1, 15)).IsFailure.Should().BeTrue();
        payable.Amount.Should().Be(1780m);
    }

    [Fact]
    public void Payable_ApplyPayment_Partial_SetsPartial()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;

        var applied = payable.ApplyPayment(1000m);

        applied.IsSuccess.Should().BeTrue();
        payable.Status.Should().Be(Payable.Partial);
    }

    [Fact]
    public void Payable_ApplyPayment_Full_SetsPaid()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;

        var applied = payable.ApplyPayment(1780m);

        applied.IsSuccess.Should().BeTrue();
        payable.Status.Should().Be(Payable.Paid);
    }

    [Fact]
    public void Payable_ApplyPayment_Zero_SetsOpen()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;
        payable.ApplyPayment(1000m);

        var applied = payable.ApplyPayment(0m);

        applied.IsSuccess.Should().BeTrue();
        payable.Status.Should().Be(Payable.Open);
    }

    [Fact]
    public void Payable_ApplyPayment_MoreThanAmount_Fails()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;

        payable.ApplyPayment(1781m).IsFailure.Should().BeTrue();
        payable.Status.Should().Be(Payable.Open);
    }

    [Fact]
    public void Payable_ApplyPayment_Negative_Fails()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;

        payable.ApplyPayment(-1m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Payable_MarkOverdue_FromOpen_Succeeds()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;

        var marked = payable.MarkOverdue();

        marked.IsSuccess.Should().BeTrue();
        payable.Status.Should().Be(Payable.Overdue);
    }

    [Fact]
    public void Payable_MarkOverdue_FromPartial_Succeeds()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;
        payable.ApplyPayment(1000m);

        var marked = payable.MarkOverdue();

        marked.IsSuccess.Should().BeTrue();
        payable.Status.Should().Be(Payable.Overdue);
    }

    [Fact]
    public void Payable_MarkOverdue_FromPaid_Fails()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;
        payable.ApplyPayment(1780m);

        payable.MarkOverdue().IsFailure.Should().BeTrue();
        payable.Status.Should().Be(Payable.Paid);
    }

    [Fact]
    public void Payable_MarkOverdue_FromOverdue_Fails()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;
        payable.MarkOverdue();

        payable.MarkOverdue().IsFailure.Should().BeTrue();
        payable.Status.Should().Be(Payable.Overdue);
    }

    [Fact]
    public void Payable_ApplyPayment_FromOverdue_MovesToPartialOrPaid()
    {
        var payable = Payable.Create(Guid.NewGuid(), Guid.NewGuid(), 1780m,
            new DateOnly(2026, 12, 31)).Value!;
        payable.MarkOverdue();

        payable.ApplyPayment(1000m).IsSuccess.Should().BeTrue();
        payable.Status.Should().Be(Payable.Partial);

        payable.ApplyPayment(1780m).IsSuccess.Should().BeTrue();
        payable.Status.Should().Be(Payable.Paid);
    }

    // ------------------------------------------------------------------
    // Receivable.
    // ------------------------------------------------------------------

    [Fact]
    public void Receivable_Create_Valid_StartsOpen_NullLinksAllowed()
    {
        var receivable = Receivable.Create(null, null, 2500m,
            new DateOnly(2026, 12, 31)).Value!;

        receivable.Status.Should().Be(Receivable.Open);
        receivable.B2bCustomerId.Should().BeNull();
        receivable.OrderId.Should().BeNull();
    }

    [Fact]
    public void Receivable_Create_WithLinks_KeepsThem()
    {
        var customerId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var receivable = Receivable.Create(customerId, orderId, 2500m,
            new DateOnly(2026, 12, 31)).Value!;

        receivable.B2bCustomerId.Should().Be(customerId);
        receivable.OrderId.Should().Be(orderId);
    }

    [Fact]
    public void Receivable_Create_ZeroAmount_Fails()
    {
        Receivable.Create(null, null, 0m, new DateOnly(2026, 12, 31))
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Receivable_Create_DefaultDueDate_Fails()
    {
        Receivable.Create(null, null, 100m, default).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Receivable_Update_Open_Succeeds()
    {
        var receivable = Receivable.Create(null, null, 2500m,
            new DateOnly(2026, 12, 31)).Value!;

        var updated = receivable.Update(2600m, new DateOnly(2027, 1, 15));

        updated.IsSuccess.Should().BeTrue();
        receivable.Amount.Should().Be(2600m);
    }

    [Fact]
    public void Receivable_Update_Partial_Fails_AndLeavesAmountUnchanged()
    {
        var receivable = Receivable.Create(null, null, 2500m,
            new DateOnly(2026, 12, 31)).Value!;
        receivable.ApplyPayment(1000m);

        receivable.Update(2600m, new DateOnly(2027, 1, 15)).IsFailure.Should().BeTrue();
        receivable.Amount.Should().Be(2500m);
    }

    [Fact]
    public void Receivable_ApplyPayment_Partial_ThenFull()
    {
        var receivable = Receivable.Create(null, null, 2500m,
            new DateOnly(2026, 12, 31)).Value!;

        receivable.ApplyPayment(1000m).IsSuccess.Should().BeTrue();
        receivable.Status.Should().Be(Receivable.Partial);

        receivable.ApplyPayment(2500m).IsSuccess.Should().BeTrue();
        receivable.Status.Should().Be(Receivable.Paid);
    }

    [Fact]
    public void Receivable_ApplyPayment_MoreThanAmount_Fails()
    {
        var receivable = Receivable.Create(null, null, 2500m,
            new DateOnly(2026, 12, 31)).Value!;

        receivable.ApplyPayment(2501m).IsFailure.Should().BeTrue();
        receivable.Status.Should().Be(Receivable.Open);
    }

    [Fact]
    public void Receivable_MarkOverdue_FromOpen_AndFromPaid()
    {
        var open = Receivable.Create(null, null, 2500m,
            new DateOnly(2026, 12, 31)).Value!;
        open.MarkOverdue().IsSuccess.Should().BeTrue();
        open.Status.Should().Be(Receivable.Overdue);

        var paid = Receivable.Create(null, null, 2500m,
            new DateOnly(2026, 12, 31)).Value!;
        paid.ApplyPayment(2500m);
        paid.MarkOverdue().IsFailure.Should().BeTrue();
        paid.Status.Should().Be(Receivable.Paid);
    }

    // ------------------------------------------------------------------
    // Payment.
    // ------------------------------------------------------------------

    [Fact]
    public void Payment_Create_AgainstPayable_Valid()
    {
        var payment = Payment.Create(Guid.NewGuid(), null, 1000m, Payment.Bank,
            DateTimeOffset.UtcNow, "NEFT-1").Value!;

        payment.PayableId.Should().NotBeNull();
        payment.ReceivableId.Should().BeNull();
        payment.Method.Should().Be(Payment.Bank);
        payment.Reference.Should().Be("NEFT-1");
    }

    [Fact]
    public void Payment_Create_AgainstReceivable_Valid()
    {
        var payment = Payment.Create(null, Guid.NewGuid(), 1000m, Payment.Upi,
            DateTimeOffset.UtcNow, null).Value!;

        payment.PayableId.Should().BeNull();
        payment.ReceivableId.Should().NotBeNull();
    }

    [Fact]
    public void Payment_Create_BothSides_Fails()
    {
        Payment.Create(Guid.NewGuid(), Guid.NewGuid(), 100m, Payment.Cash,
            DateTimeOffset.UtcNow, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Payment_Create_NeitherSide_Fails()
    {
        Payment.Create(null, null, 100m, Payment.Cash, DateTimeOffset.UtcNow, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Payment_Create_ZeroAmount_Fails()
    {
        Payment.Create(Guid.NewGuid(), null, 0m, Payment.Cash, DateTimeOffset.UtcNow, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Payment_Create_InvalidMethod_Fails()
    {
        Payment.Create(Guid.NewGuid(), null, 100m, "CHEQUE", DateTimeOffset.UtcNow, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Payment_Create_EachMethod_Accepted()
    {
        Payment.Create(Guid.NewGuid(), null, 100m, Payment.Cash, DateTimeOffset.UtcNow, null)
            .IsSuccess.Should().BeTrue();
        Payment.Create(Guid.NewGuid(), null, 100m, Payment.Bank, DateTimeOffset.UtcNow, null)
            .IsSuccess.Should().BeTrue();
        Payment.Create(Guid.NewGuid(), null, 100m, Payment.Upi, DateTimeOffset.UtcNow, null)
            .IsSuccess.Should().BeTrue();
        Payment.Create(Guid.NewGuid(), null, 100m, Payment.Card, DateTimeOffset.UtcNow, null)
            .IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Payment_Create_DefaultPaidAt_Fails()
    {
        Payment.Create(Guid.NewGuid(), null, 100m, Payment.Cash, default, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Payment_Create_Reference_Trimmed()
    {
        var payment = Payment.Create(Guid.NewGuid(), null, 100m, Payment.Cash,
            DateTimeOffset.UtcNow, "  UPI-99  ").Value!;

        payment.Reference.Should().Be("UPI-99");
    }

    // ------------------------------------------------------------------
    // Settlement.
    // ------------------------------------------------------------------

    [Fact]
    public void Settlement_Create_Valid_StartsDraft_NotReconciled()
    {
        var settlement = Settlement.Create(new DateOnly(2026, 12, 4), "  BANK  ", 5330m).Value!;

        settlement.Status.Should().Be(Settlement.Draft);
        settlement.Method.Should().Be("BANK");
        settlement.Amount.Should().Be(5330m);
        settlement.Reconciled.Should().BeFalse();
    }

    [Fact]
    public void Settlement_Create_DefaultDate_Fails()
    {
        Settlement.Create(default, "BANK", 100m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Settlement_Create_EmptyMethod_Fails()
    {
        Settlement.Create(new DateOnly(2026, 12, 4), "", 100m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Settlement_Create_ZeroAmount_Fails()
    {
        // Slice 12: zero is a fully-short courier/COD settlement (expected
        // amount carries the shortage); negative still fails.
        Settlement.Create(new DateOnly(2026, 12, 4), "BANK", 0m).IsSuccess.Should().BeTrue();
        Settlement.Create(new DateOnly(2026, 12, 4), "BANK", -1m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Settlement_Complete_Draft_Succeeds()
    {
        var settlement = Settlement.Create(new DateOnly(2026, 12, 4), "BANK", 5330m).Value!;

        var completed = settlement.Complete();

        completed.IsSuccess.Should().BeTrue();
        settlement.Status.Should().Be(Settlement.Completed);
    }

    [Fact]
    public void Settlement_Complete_Twice_Fails()
    {
        var settlement = Settlement.Create(new DateOnly(2026, 12, 4), "BANK", 5330m).Value!;
        settlement.Complete();

        settlement.Complete().IsFailure.Should().BeTrue();
        settlement.Status.Should().Be(Settlement.Completed);
    }

    [Fact]
    public void Settlement_Fail_Draft_Succeeds()
    {
        var settlement = Settlement.Create(new DateOnly(2026, 12, 4), "BANK", 5330m).Value!;

        var failed = settlement.Fail();

        failed.IsSuccess.Should().BeTrue();
        settlement.Status.Should().Be(Settlement.Failed);
    }

    [Fact]
    public void Settlement_Fail_AfterComplete_Fails()
    {
        var settlement = Settlement.Create(new DateOnly(2026, 12, 4), "BANK", 5330m).Value!;
        settlement.Complete();

        settlement.Fail().IsFailure.Should().BeTrue();
        settlement.Status.Should().Be(Settlement.Completed);
    }

    [Fact]
    public void Settlement_MarkReconciled_Completed_Succeeds()
    {
        var settlement = Settlement.Create(new DateOnly(2026, 12, 4), "BANK", 5330m).Value!;
        settlement.Complete();

        var reconciled = settlement.MarkReconciled();

        reconciled.IsSuccess.Should().BeTrue();
        settlement.Reconciled.Should().BeTrue();
    }

    [Fact]
    public void Settlement_MarkReconciled_Draft_Fails()
    {
        var settlement = Settlement.Create(new DateOnly(2026, 12, 4), "BANK", 5330m).Value!;

        settlement.MarkReconciled().IsFailure.Should().BeTrue();
        settlement.Reconciled.Should().BeFalse();
    }

    [Fact]
    public void Settlement_MarkReconciled_Failed_Fails()
    {
        var settlement = Settlement.Create(new DateOnly(2026, 12, 4), "BANK", 5330m).Value!;
        settlement.Fail();

        settlement.MarkReconciled().IsFailure.Should().BeTrue();
        settlement.Reconciled.Should().BeFalse();
    }

    [Fact]
    public void Settlement_MarkReconciled_Twice_Fails()
    {
        var settlement = Settlement.Create(new DateOnly(2026, 12, 4), "BANK", 5330m).Value!;
        settlement.Complete();
        settlement.MarkReconciled();

        settlement.MarkReconciled().IsFailure.Should().BeTrue();
        settlement.Reconciled.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // BankAccount.
    // ------------------------------------------------------------------

    [Fact]
    public void BankAccount_Create_Valid_StartsActive_TrimsFields()
    {
        var account = BankAccount.Create("  HDFC Bank  ", "  ****1234  ", "  HDFC0001234  ").Value!;

        account.Status.Should().Be(BankAccount.Active);
        account.BankName.Should().Be("HDFC Bank");
        account.AccountNumberMasked.Should().Be("****1234");
        account.Ifsc.Should().Be("HDFC0001234");
    }

    [Fact]
    public void BankAccount_Create_NullIfsc_Valid()
    {
        var account = BankAccount.Create("SBI", "****5678", null).Value!;

        account.Ifsc.Should().BeNull();
    }

    [Fact]
    public void BankAccount_Create_EmptyBankName_Fails()
    {
        BankAccount.Create("", "****1234", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void BankAccount_Create_EmptyMaskedNumber_Fails()
    {
        BankAccount.Create("HDFC Bank", "", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void BankAccount_Update_Valid_ReplacesFields()
    {
        var account = BankAccount.Create("HDFC Bank", "****1234", "HDFC0001234").Value!;

        var updated = account.Update("SBI", "****5678", null);

        updated.IsSuccess.Should().BeTrue();
        account.BankName.Should().Be("SBI");
        account.AccountNumberMasked.Should().Be("****5678");
        account.Ifsc.Should().BeNull();
    }

    [Fact]
    public void BankAccount_Update_EmptyBankName_Fails_AndLeavesFieldsUnchanged()
    {
        var account = BankAccount.Create("HDFC Bank", "****1234", "HDFC0001234").Value!;

        account.Update("", "****1234", null).IsFailure.Should().BeTrue();
        account.BankName.Should().Be("HDFC Bank");
    }

    [Fact]
    public void BankAccount_Activate_Deactivate_Guards()
    {
        var account = BankAccount.Create("HDFC Bank", "****1234", null).Value!;

        account.Activate().IsFailure.Should().BeTrue();
        account.Deactivate().IsSuccess.Should().BeTrue();
        account.Status.Should().Be(BankAccount.Inactive);

        account.Deactivate().IsFailure.Should().BeTrue();
        account.Activate().IsSuccess.Should().BeTrue();
        account.Status.Should().Be(BankAccount.Active);
    }

    // ------------------------------------------------------------------
    // Budget.
    // ------------------------------------------------------------------

    [Fact]
    public void Budget_Create_Valid_StartsDraft()
    {
        var budget = Budget.Create("  FY26  ", "  PROCUREMENT  ", 100000m).Value!;

        budget.Status.Should().Be(Budget.Draft);
        budget.FiscalYear.Should().Be("FY26");
        budget.Module.Should().Be("PROCUREMENT");
        budget.Amount.Should().Be(100000m);
    }

    [Fact]
    public void Budget_Create_EmptyFiscalYear_Fails()
    {
        Budget.Create("", "PROCUREMENT", 100000m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Budget_Create_EmptyModule_Fails()
    {
        Budget.Create("FY26", "", 100000m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Budget_Create_ZeroAmount_Fails()
    {
        Budget.Create("FY26", "PROCUREMENT", 0m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Budget_Update_Draft_Succeeds()
    {
        var budget = Budget.Create("FY26", "PROCUREMENT", 100000m).Value!;

        var updated = budget.Update("FY27", "INVENTORY", 200000m);

        updated.IsSuccess.Should().BeTrue();
        budget.FiscalYear.Should().Be("FY27");
        budget.Module.Should().Be("INVENTORY");
        budget.Amount.Should().Be(200000m);
    }

    [Fact]
    public void Budget_Update_Approved_Fails_AndLeavesFieldsUnchanged()
    {
        var budget = Budget.Create("FY26", "PROCUREMENT", 100000m).Value!;
        budget.Approve();

        budget.Update("FY27", "INVENTORY", 200000m).IsFailure.Should().BeTrue();
        budget.FiscalYear.Should().Be("FY26");
        budget.Amount.Should().Be(100000m);
    }

    [Fact]
    public void Budget_Update_EmptyModule_Fails()
    {
        var budget = Budget.Create("FY26", "PROCUREMENT", 100000m).Value!;

        budget.Update("FY27", "", 200000m).IsFailure.Should().BeTrue();
        budget.Module.Should().Be("PROCUREMENT");
    }

    [Fact]
    public void Budget_Approve_Draft_Succeeds()
    {
        var budget = Budget.Create("FY26", "PROCUREMENT", 100000m).Value!;

        var approved = budget.Approve();

        approved.IsSuccess.Should().BeTrue();
        budget.Status.Should().Be(Budget.Approved);
    }

    [Fact]
    public void Budget_Approve_Twice_Fails()
    {
        var budget = Budget.Create("FY26", "PROCUREMENT", 100000m).Value!;
        budget.Approve();

        budget.Approve().IsFailure.Should().BeTrue();
        budget.Status.Should().Be(Budget.Approved);
    }
}
