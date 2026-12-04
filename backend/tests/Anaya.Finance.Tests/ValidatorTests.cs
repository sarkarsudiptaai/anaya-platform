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
using Anaya.Finance.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.Finance.Tests;

/// <summary>
/// One valid + one invalid case per validator (30 commands + 17 queries =
/// 47). The two MarkOverdue sweep commands have no validator by design, so
/// there is no fact for them. Validators mirror the domain invariants and
/// the DDL CHECK values; uniqueness and state are checked in handlers,
/// never here. Nested rules report PropertyName as Request.&lt;field&gt; —
/// the "Request." prefix is asserted wherever a *Request record is involved,
/// because the Api's 400 responses surface these names to clients.
/// </summary>
public sealed class ValidatorTests
{
    private static void Valid<T>(IValidator<T> validator, T instance) =>
        validator.Validate(instance).IsValid.Should().BeTrue();

    private static void Invalid<T>(IValidator<T> validator, T instance, string propertyName) =>
        validator.Validate(instance).Errors.Should()
            .Contain(e => e.PropertyName == propertyName);

    private static CreateGlAccountRequest ValidGlAccountRequest(string code = "1000") =>
        new(code, "Cash", GlAccount.Asset, null);

    private static CreateJournalEntryRequest ValidJournalEntryRequest(string number = "JE-1") =>
        new(number, new DateOnly(2026, 12, 4), "MANUAL", Guid.NewGuid(), null, null);

    // ------------------------------------------------------------------
    // GL account commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateGlAccount_Valid_And_Invalid()
    {
        var validator = new CreateGlAccountCommandValidator();
        Valid(validator, new CreateGlAccountCommand(ValidGlAccountRequest()));

        Invalid(validator, new CreateGlAccountCommand(ValidGlAccountRequest() with
            { Code = "" }), "Request.Code");
        Invalid(validator, new CreateGlAccountCommand(ValidGlAccountRequest() with
            { Code = new string('C', 65) }), "Request.Code");
        Invalid(validator, new CreateGlAccountCommand(ValidGlAccountRequest() with
            { Name = "" }), "Request.Name");
        Invalid(validator, new CreateGlAccountCommand(ValidGlAccountRequest() with
            { Name = new string('N', 201) }), "Request.Name");
        Invalid(validator, new CreateGlAccountCommand(ValidGlAccountRequest() with
            { AccountType = "" }), "Request.AccountType");
        Invalid(validator, new CreateGlAccountCommand(ValidGlAccountRequest() with
            { AccountType = new string('A', 33) }), "Request.AccountType");
        Invalid(validator, new CreateGlAccountCommand(ValidGlAccountRequest() with
            { ParentId = Guid.Empty }), "Request.ParentId");
    }

    [Fact]
    public void UpdateGlAccount_Valid_And_Invalid()
    {
        var validator = new UpdateGlAccountCommandValidator();
        Valid(validator, new UpdateGlAccountCommand(Guid.NewGuid(),
            new UpdateGlAccountRequest("Cash in Hand")));

        Invalid(validator, new UpdateGlAccountCommand(Guid.Empty,
            new UpdateGlAccountRequest("Cash in Hand")), "GlAccountId");
        Invalid(validator, new UpdateGlAccountCommand(Guid.NewGuid(),
            new UpdateGlAccountRequest("")), "Request.Name");
        Invalid(validator, new UpdateGlAccountCommand(Guid.NewGuid(),
            new UpdateGlAccountRequest(new string('N', 201))), "Request.Name");
    }

    [Fact]
    public void DeleteGlAccount_Valid_And_Invalid()
    {
        var validator = new DeleteGlAccountCommandValidator();
        Valid(validator, new DeleteGlAccountCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteGlAccountCommand(Guid.Empty), "GlAccountId");
    }

    [Fact]
    public void ActivateGlAccount_Valid_And_Invalid()
    {
        var validator = new ActivateGlAccountCommandValidator();
        Valid(validator, new ActivateGlAccountCommand(Guid.NewGuid()));

        Invalid(validator, new ActivateGlAccountCommand(Guid.Empty), "GlAccountId");
    }

    [Fact]
    public void DeactivateGlAccount_Valid_And_Invalid()
    {
        var validator = new DeactivateGlAccountCommandValidator();
        Valid(validator, new DeactivateGlAccountCommand(Guid.NewGuid()));

        Invalid(validator, new DeactivateGlAccountCommand(Guid.Empty), "GlAccountId");
    }

    // ------------------------------------------------------------------
    // Journal entry commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateJournalEntry_Valid_And_Invalid()
    {
        var validator = new CreateJournalEntryCommandValidator();
        Valid(validator, new CreateJournalEntryCommand(ValidJournalEntryRequest()));
        Valid(validator, new CreateJournalEntryCommand(ValidJournalEntryRequest() with
            { Narration = "Day sale", IdempotencyKey = "KEY-1" }));

        Invalid(validator, new CreateJournalEntryCommand(ValidJournalEntryRequest() with
            { EntryNumber = "" }), "Request.EntryNumber");
        Invalid(validator, new CreateJournalEntryCommand(ValidJournalEntryRequest() with
            { EntryNumber = new string('J', 65) }), "Request.EntryNumber");
        Invalid(validator, new CreateJournalEntryCommand(ValidJournalEntryRequest() with
            { EntryDate = default }), "Request.EntryDate");
        Invalid(validator, new CreateJournalEntryCommand(ValidJournalEntryRequest() with
            { SourceType = "" }), "Request.SourceType");
        Invalid(validator, new CreateJournalEntryCommand(ValidJournalEntryRequest() with
            { SourceType = new string('S', 65) }), "Request.SourceType");
        Invalid(validator, new CreateJournalEntryCommand(ValidJournalEntryRequest() with
            { SourceId = Guid.Empty }), "Request.SourceId");
        Invalid(validator, new CreateJournalEntryCommand(ValidJournalEntryRequest() with
            { Narration = new string('N', 501) }), "Request.Narration");
        Invalid(validator, new CreateJournalEntryCommand(ValidJournalEntryRequest() with
            { IdempotencyKey = "" }), "Request.IdempotencyKey");
        Invalid(validator, new CreateJournalEntryCommand(ValidJournalEntryRequest() with
            { IdempotencyKey = new string('K', 129) }), "Request.IdempotencyKey");
    }

    [Fact]
    public void UpdateJournalEntry_Valid_And_Invalid()
    {
        var validator = new UpdateJournalEntryCommandValidator();
        Valid(validator, new UpdateJournalEntryCommand(Guid.NewGuid(),
            new UpdateJournalEntryRequest("Corrected", new DateOnly(2026, 12, 5))));
        Valid(validator, new UpdateJournalEntryCommand(Guid.NewGuid(),
            new UpdateJournalEntryRequest(null, new DateOnly(2026, 12, 5))));

        Invalid(validator, new UpdateJournalEntryCommand(Guid.Empty,
            new UpdateJournalEntryRequest(null, new DateOnly(2026, 12, 5))),
            "JournalEntryId");
        Invalid(validator, new UpdateJournalEntryCommand(Guid.NewGuid(),
            new UpdateJournalEntryRequest(new string('N', 501), new DateOnly(2026, 12, 5))),
            "Request.Narration");
        Invalid(validator, new UpdateJournalEntryCommand(Guid.NewGuid(),
            new UpdateJournalEntryRequest(null, default)), "Request.EntryDate");
    }

    [Fact]
    public void DeleteJournalEntry_Valid_And_Invalid()
    {
        var validator = new DeleteJournalEntryCommandValidator();
        Valid(validator, new DeleteJournalEntryCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteJournalEntryCommand(Guid.Empty), "JournalEntryId");
    }

    [Fact]
    public void AddJournalLine_Valid_And_Invalid()
    {
        var validator = new AddJournalLineCommandValidator();
        Valid(validator, new AddJournalLineCommand(Guid.NewGuid(),
            new AddJournalLineRequest(Guid.NewGuid(), 330m, 0m)));

        Invalid(validator, new AddJournalLineCommand(Guid.Empty,
            new AddJournalLineRequest(Guid.NewGuid(), 100m, 0m)), "JournalEntryId");
        Invalid(validator, new AddJournalLineCommand(Guid.NewGuid(),
            new AddJournalLineRequest(Guid.Empty, 100m, 0m)), "Request.GlAccountId");
        Invalid(validator, new AddJournalLineCommand(Guid.NewGuid(),
            new AddJournalLineRequest(Guid.NewGuid(), -1m, 0m)), "Request.Debit");
        Invalid(validator, new AddJournalLineCommand(Guid.NewGuid(),
            new AddJournalLineRequest(Guid.NewGuid(), 0m, -1m)), "Request.Credit");
    }

    [Fact]
    public void RemoveJournalLine_Valid_And_Invalid()
    {
        var validator = new RemoveJournalLineCommandValidator();
        Valid(validator, new RemoveJournalLineCommand(Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new RemoveJournalLineCommand(Guid.Empty, Guid.NewGuid()),
            "JournalEntryId");
        Invalid(validator, new RemoveJournalLineCommand(Guid.NewGuid(), Guid.Empty),
            "JournalLineId");
    }

    [Fact]
    public void PostJournalEntry_Valid_And_Invalid()
    {
        var validator = new PostJournalEntryCommandValidator();
        Valid(validator, new PostJournalEntryCommand(Guid.NewGuid()));

        Invalid(validator, new PostJournalEntryCommand(Guid.Empty), "JournalEntryId");
    }

    [Fact]
    public void ReverseJournalEntry_Valid_And_Invalid()
    {
        var validator = new ReverseJournalEntryCommandValidator();
        Valid(validator, new ReverseJournalEntryCommand(Guid.NewGuid()));

        Invalid(validator, new ReverseJournalEntryCommand(Guid.Empty), "JournalEntryId");
    }

    // ------------------------------------------------------------------
    // Payable commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreatePayable_Valid_And_Invalid()
    {
        var validator = new CreatePayableCommandValidator();
        Valid(validator, new CreatePayableCommand(new CreatePayableRequest(
            Guid.NewGuid(), Guid.NewGuid(), 1780m, new DateOnly(2026, 12, 31))));

        Invalid(validator, new CreatePayableCommand(new CreatePayableRequest(
            Guid.Empty, Guid.NewGuid(), 1780m, new DateOnly(2026, 12, 31))),
            "Request.SupplierId");
        Invalid(validator, new CreatePayableCommand(new CreatePayableRequest(
            Guid.NewGuid(), Guid.Empty, 1780m, new DateOnly(2026, 12, 31))),
            "Request.InvoiceId");
        Invalid(validator, new CreatePayableCommand(new CreatePayableRequest(
            Guid.NewGuid(), Guid.NewGuid(), 0m, new DateOnly(2026, 12, 31))),
            "Request.Amount");
        Invalid(validator, new CreatePayableCommand(new CreatePayableRequest(
            Guid.NewGuid(), Guid.NewGuid(), 1780m, default)),
            "Request.DueDate");
    }

    [Fact]
    public void UpdatePayable_Valid_And_Invalid()
    {
        var validator = new UpdatePayableCommandValidator();
        Valid(validator, new UpdatePayableCommand(Guid.NewGuid(),
            new UpdatePayableRequest(1800m, new DateOnly(2027, 1, 15))));

        Invalid(validator, new UpdatePayableCommand(Guid.Empty,
            new UpdatePayableRequest(1800m, new DateOnly(2027, 1, 15))), "PayableId");
        Invalid(validator, new UpdatePayableCommand(Guid.NewGuid(),
            new UpdatePayableRequest(0m, new DateOnly(2027, 1, 15))), "Request.Amount");
        Invalid(validator, new UpdatePayableCommand(Guid.NewGuid(),
            new UpdatePayableRequest(1800m, default)), "Request.DueDate");
    }

    // ------------------------------------------------------------------
    // Receivable commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateReceivable_Valid_And_Invalid()
    {
        var validator = new CreateReceivableCommandValidator();
        Valid(validator, new CreateReceivableCommand(new CreateReceivableRequest(
            Guid.NewGuid(), Guid.NewGuid(), 2500m, new DateOnly(2026, 12, 31))));
        Valid(validator, new CreateReceivableCommand(new CreateReceivableRequest(
            null, null, 2500m, new DateOnly(2026, 12, 31))));

        Invalid(validator, new CreateReceivableCommand(new CreateReceivableRequest(
            Guid.Empty, null, 2500m, new DateOnly(2026, 12, 31))),
            "Request.B2bCustomerId");
        Invalid(validator, new CreateReceivableCommand(new CreateReceivableRequest(
            null, Guid.Empty, 2500m, new DateOnly(2026, 12, 31))),
            "Request.OrderId");
        Invalid(validator, new CreateReceivableCommand(new CreateReceivableRequest(
            null, null, 0m, new DateOnly(2026, 12, 31))),
            "Request.Amount");
        Invalid(validator, new CreateReceivableCommand(new CreateReceivableRequest(
            null, null, 2500m, default)),
            "Request.DueDate");
    }

    [Fact]
    public void UpdateReceivable_Valid_And_Invalid()
    {
        var validator = new UpdateReceivableCommandValidator();
        Valid(validator, new UpdateReceivableCommand(Guid.NewGuid(),
            new UpdateReceivableRequest(2600m, new DateOnly(2027, 1, 15))));

        Invalid(validator, new UpdateReceivableCommand(Guid.Empty,
            new UpdateReceivableRequest(2600m, new DateOnly(2027, 1, 15))), "ReceivableId");
        Invalid(validator, new UpdateReceivableCommand(Guid.NewGuid(),
            new UpdateReceivableRequest(0m, new DateOnly(2027, 1, 15))), "Request.Amount");
        Invalid(validator, new UpdateReceivableCommand(Guid.NewGuid(),
            new UpdateReceivableRequest(2600m, default)), "Request.DueDate");
    }

    // ------------------------------------------------------------------
    // Payment commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreatePayment_Valid_And_Invalid()
    {
        var validator = new CreatePaymentCommandValidator();
        Valid(validator, new CreatePaymentCommand(new CreatePaymentRequest(
            Guid.NewGuid(), null, 1000m, Payment.Cash, DateTimeOffset.UtcNow, null)));
        Valid(validator, new CreatePaymentCommand(new CreatePaymentRequest(
            null, Guid.NewGuid(), 1000m, Payment.Upi, DateTimeOffset.UtcNow, "UPI-1")));

        Invalid(validator, new CreatePaymentCommand(new CreatePaymentRequest(
            Guid.NewGuid(), null, 0m, Payment.Cash, DateTimeOffset.UtcNow, null)),
            "Request.Amount");
        Invalid(validator, new CreatePaymentCommand(new CreatePaymentRequest(
            Guid.NewGuid(), null, 1000m, "", DateTimeOffset.UtcNow, null)),
            "Request.Method");
        Invalid(validator, new CreatePaymentCommand(new CreatePaymentRequest(
            Guid.NewGuid(), null, 1000m, new string('M', 33), DateTimeOffset.UtcNow, null)),
            "Request.Method");
        Invalid(validator, new CreatePaymentCommand(new CreatePaymentRequest(
            Guid.NewGuid(), null, 1000m, Payment.Cash, default, null)),
            "Request.PaidAt");
        Invalid(validator, new CreatePaymentCommand(new CreatePaymentRequest(
            Guid.NewGuid(), null, 1000m, Payment.Cash, DateTimeOffset.UtcNow,
            new string('R', 201))),
            "Request.Reference");
    }

    // ------------------------------------------------------------------
    // Settlement commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateSettlement_Valid_And_Invalid()
    {
        var validator = new CreateSettlementCommandValidator();
        Valid(validator, new CreateSettlementCommand(new CreateSettlementRequest(
            new DateOnly(2026, 12, 4), "BANK", 5330m)));

        Invalid(validator, new CreateSettlementCommand(new CreateSettlementRequest(
            default, "BANK", 5330m)), "Request.SettlementDate");
        Invalid(validator, new CreateSettlementCommand(new CreateSettlementRequest(
            new DateOnly(2026, 12, 4), "", 5330m)), "Request.Method");
        Invalid(validator, new CreateSettlementCommand(new CreateSettlementRequest(
            new DateOnly(2026, 12, 4), new string('M', 65), 5330m)), "Request.Method");
        Invalid(validator, new CreateSettlementCommand(new CreateSettlementRequest(
            new DateOnly(2026, 12, 4), "BANK", 0m)), "Request.Amount");
    }

    [Fact]
    public void CompleteSettlement_Valid_And_Invalid()
    {
        var validator = new CompleteSettlementCommandValidator();
        Valid(validator, new CompleteSettlementCommand(Guid.NewGuid()));

        Invalid(validator, new CompleteSettlementCommand(Guid.Empty), "SettlementId");
    }

    [Fact]
    public void FailSettlement_Valid_And_Invalid()
    {
        var validator = new FailSettlementCommandValidator();
        Valid(validator, new FailSettlementCommand(Guid.NewGuid()));

        Invalid(validator, new FailSettlementCommand(Guid.Empty), "SettlementId");
    }

    [Fact]
    public void ReconcileSettlement_Valid_And_Invalid()
    {
        var validator = new ReconcileSettlementCommandValidator();
        Valid(validator, new ReconcileSettlementCommand(Guid.NewGuid()));

        Invalid(validator, new ReconcileSettlementCommand(Guid.Empty), "SettlementId");
    }

    // ------------------------------------------------------------------
    // Bank account commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateBankAccount_Valid_And_Invalid()
    {
        var validator = new CreateBankAccountCommandValidator();
        Valid(validator, new CreateBankAccountCommand(new CreateBankAccountRequest(
            "HDFC Bank", "****1234", "HDFC0001234")));
        Valid(validator, new CreateBankAccountCommand(new CreateBankAccountRequest(
            "SBI", "****5678", null)));

        Invalid(validator, new CreateBankAccountCommand(new CreateBankAccountRequest(
            "", "****1234", null)), "Request.BankName");
        Invalid(validator, new CreateBankAccountCommand(new CreateBankAccountRequest(
            new string('B', 201), "****1234", null)), "Request.BankName");
        Invalid(validator, new CreateBankAccountCommand(new CreateBankAccountRequest(
            "HDFC Bank", "", null)), "Request.AccountNumberMasked");
        Invalid(validator, new CreateBankAccountCommand(new CreateBankAccountRequest(
            "HDFC Bank", new string('9', 65), null)), "Request.AccountNumberMasked");
        Invalid(validator, new CreateBankAccountCommand(new CreateBankAccountRequest(
            "HDFC Bank", "****1234", new string('I', 33))), "Request.Ifsc");
    }

    [Fact]
    public void UpdateBankAccount_Valid_And_Invalid()
    {
        var validator = new UpdateBankAccountCommandValidator();
        Valid(validator, new UpdateBankAccountCommand(Guid.NewGuid(),
            new UpdateBankAccountRequest("SBI", "****5678", null)));

        Invalid(validator, new UpdateBankAccountCommand(Guid.Empty,
            new UpdateBankAccountRequest("SBI", "****5678", null)), "BankAccountId");
        Invalid(validator, new UpdateBankAccountCommand(Guid.NewGuid(),
            new UpdateBankAccountRequest("", "****5678", null)), "Request.BankName");
        Invalid(validator, new UpdateBankAccountCommand(Guid.NewGuid(),
            new UpdateBankAccountRequest("SBI", "", null)), "Request.AccountNumberMasked");
        Invalid(validator, new UpdateBankAccountCommand(Guid.NewGuid(),
            new UpdateBankAccountRequest("SBI", "****5678", new string('I', 33))),
            "Request.Ifsc");
    }

    [Fact]
    public void DeleteBankAccount_Valid_And_Invalid()
    {
        var validator = new DeleteBankAccountCommandValidator();
        Valid(validator, new DeleteBankAccountCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteBankAccountCommand(Guid.Empty), "BankAccountId");
    }

    [Fact]
    public void ActivateBankAccount_Valid_And_Invalid()
    {
        var validator = new ActivateBankAccountCommandValidator();
        Valid(validator, new ActivateBankAccountCommand(Guid.NewGuid()));

        Invalid(validator, new ActivateBankAccountCommand(Guid.Empty), "BankAccountId");
    }

    [Fact]
    public void DeactivateBankAccount_Valid_And_Invalid()
    {
        var validator = new DeactivateBankAccountCommandValidator();
        Valid(validator, new DeactivateBankAccountCommand(Guid.NewGuid()));

        Invalid(validator, new DeactivateBankAccountCommand(Guid.Empty), "BankAccountId");
    }

    // ------------------------------------------------------------------
    // Budget commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateBudget_Valid_And_Invalid()
    {
        var validator = new CreateBudgetCommandValidator();
        Valid(validator, new CreateBudgetCommand(
            new CreateBudgetRequest("FY26", "PROCUREMENT", 100000m)));

        Invalid(validator, new CreateBudgetCommand(
            new CreateBudgetRequest("", "PROCUREMENT", 100000m)), "Request.FiscalYear");
        Invalid(validator, new CreateBudgetCommand(
            new CreateBudgetRequest(new string('F', 33), "PROCUREMENT", 100000m)),
            "Request.FiscalYear");
        Invalid(validator, new CreateBudgetCommand(
            new CreateBudgetRequest("FY26", "", 100000m)), "Request.Module");
        Invalid(validator, new CreateBudgetCommand(
            new CreateBudgetRequest("FY26", new string('M', 65), 100000m)), "Request.Module");
        Invalid(validator, new CreateBudgetCommand(
            new CreateBudgetRequest("FY26", "PROCUREMENT", 0m)), "Request.Amount");
    }

    [Fact]
    public void UpdateBudget_Valid_And_Invalid()
    {
        var validator = new UpdateBudgetCommandValidator();
        Valid(validator, new UpdateBudgetCommand(Guid.NewGuid(),
            new UpdateBudgetRequest("FY27", "INVENTORY", 200000m)));

        Invalid(validator, new UpdateBudgetCommand(Guid.Empty,
            new UpdateBudgetRequest("FY27", "INVENTORY", 200000m)), "BudgetId");
        Invalid(validator, new UpdateBudgetCommand(Guid.NewGuid(),
            new UpdateBudgetRequest("", "INVENTORY", 200000m)), "Request.FiscalYear");
        Invalid(validator, new UpdateBudgetCommand(Guid.NewGuid(),
            new UpdateBudgetRequest("FY27", "", 200000m)), "Request.Module");
        Invalid(validator, new UpdateBudgetCommand(Guid.NewGuid(),
            new UpdateBudgetRequest("FY27", "INVENTORY", 0m)), "Request.Amount");
    }

    [Fact]
    public void DeleteBudget_Valid_And_Invalid()
    {
        var validator = new DeleteBudgetCommandValidator();
        Valid(validator, new DeleteBudgetCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteBudgetCommand(Guid.Empty), "BudgetId");
    }

    [Fact]
    public void ApproveBudget_Valid_And_Invalid()
    {
        var validator = new ApproveBudgetCommandValidator();
        Valid(validator, new ApproveBudgetCommand(Guid.NewGuid()));

        Invalid(validator, new ApproveBudgetCommand(Guid.Empty), "BudgetId");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetGlAccountById_Valid_And_Invalid()
    {
        var validator = new GetGlAccountByIdQueryValidator();
        Valid(validator, new GetGlAccountByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetGlAccountByIdQuery(Guid.Empty), "GlAccountId");
    }

    [Fact]
    public void ListGlAccounts_Valid_And_Invalid()
    {
        var validator = new ListGlAccountsQueryValidator();
        Valid(validator, new ListGlAccountsQuery(
            new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListGlAccountsQuery(
            new PaginationParams(1, 20), GlAccount.Active, GlAccount.Asset, Guid.NewGuid()));

        Invalid(validator, new ListGlAccountsQuery(
            new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListGlAccountsQuery(
            new PaginationParams(1, 0), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListGlAccountsQuery(
            new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListGlAccountsQuery(
            new PaginationParams(1, 20), "WRONG", null, null), "Status");
        Invalid(validator, new ListGlAccountsQuery(
            new PaginationParams(1, 20), null, "WRONG", null), "AccountType");
        Invalid(validator, new ListGlAccountsQuery(
            new PaginationParams(1, 20), null, null, Guid.Empty), "ParentId");
    }

    [Fact]
    public void GetJournalEntryById_Valid_And_Invalid()
    {
        var validator = new GetJournalEntryByIdQueryValidator();
        Valid(validator, new GetJournalEntryByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetJournalEntryByIdQuery(Guid.Empty), "JournalEntryId");
    }

    [Fact]
    public void ListJournalEntries_Valid_And_Invalid()
    {
        var validator = new ListJournalEntriesQueryValidator();
        Valid(validator, new ListJournalEntriesQuery(
            new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListJournalEntriesQuery(
            new PaginationParams(1, 20), JournalEntry.Posted, "POS_SALE", Guid.NewGuid()));

        Invalid(validator, new ListJournalEntriesQuery(
            new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListJournalEntriesQuery(
            new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListJournalEntriesQuery(
            new PaginationParams(1, 20), "WRONG", null, null), "Status");
        Invalid(validator, new ListJournalEntriesQuery(
            new PaginationParams(1, 20), null, new string('S', 65), null), "SourceType");
        Invalid(validator, new ListJournalEntriesQuery(
            new PaginationParams(1, 20), null, null, Guid.Empty), "SourceId");
    }

    [Fact]
    public void ListJournalLines_Valid_And_Invalid()
    {
        var validator = new ListJournalLinesQueryValidator();
        Valid(validator, new ListJournalLinesQuery(Guid.NewGuid(), new PaginationParams(1, 20)));

        Invalid(validator, new ListJournalLinesQuery(Guid.Empty, new PaginationParams(1, 20)),
            "JournalEntryId");
        Invalid(validator, new ListJournalLinesQuery(Guid.NewGuid(), new PaginationParams(0, 20)),
            "Paging.Page");
        Invalid(validator, new ListJournalLinesQuery(Guid.NewGuid(), new PaginationParams(1, 101)),
            "Paging.PageSize");
    }

    [Fact]
    public void GetPayableById_Valid_And_Invalid()
    {
        var validator = new GetPayableByIdQueryValidator();
        Valid(validator, new GetPayableByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetPayableByIdQuery(Guid.Empty), "PayableId");
    }

    [Fact]
    public void ListPayables_Valid_And_Invalid()
    {
        var validator = new ListPayablesQueryValidator();
        Valid(validator, new ListPayablesQuery(new PaginationParams(1, 20), null, null));
        Valid(validator, new ListPayablesQuery(
            new PaginationParams(1, 20), Payable.Paid, Guid.NewGuid()));

        Invalid(validator, new ListPayablesQuery(
            new PaginationParams(0, 20), null, null), "Paging.Page");
        Invalid(validator, new ListPayablesQuery(
            new PaginationParams(1, 101), null, null), "Paging.PageSize");
        Invalid(validator, new ListPayablesQuery(
            new PaginationParams(1, 20), "WRONG", null), "Status");
        Invalid(validator, new ListPayablesQuery(
            new PaginationParams(1, 20), null, Guid.Empty), "SupplierId");
    }

    [Fact]
    public void GetReceivableById_Valid_And_Invalid()
    {
        var validator = new GetReceivableByIdQueryValidator();
        Valid(validator, new GetReceivableByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetReceivableByIdQuery(Guid.Empty), "ReceivableId");
    }

    [Fact]
    public void ListReceivables_Valid_And_Invalid()
    {
        var validator = new ListReceivablesQueryValidator();
        Valid(validator, new ListReceivablesQuery(new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListReceivablesQuery(
            new PaginationParams(1, 20), Receivable.Open, Guid.NewGuid(), Guid.NewGuid()));

        Invalid(validator, new ListReceivablesQuery(
            new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListReceivablesQuery(
            new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListReceivablesQuery(
            new PaginationParams(1, 20), "WRONG", null, null), "Status");
        Invalid(validator, new ListReceivablesQuery(
            new PaginationParams(1, 20), null, Guid.Empty, null), "B2bCustomerId");
        Invalid(validator, new ListReceivablesQuery(
            new PaginationParams(1, 20), null, null, Guid.Empty), "OrderId");
    }

    [Fact]
    public void GetPaymentById_Valid_And_Invalid()
    {
        var validator = new GetPaymentByIdQueryValidator();
        Valid(validator, new GetPaymentByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetPaymentByIdQuery(Guid.Empty), "PaymentId");
    }

    [Fact]
    public void ListPayments_Valid_And_Invalid()
    {
        var validator = new ListPaymentsQueryValidator();
        Valid(validator, new ListPaymentsQuery(new PaginationParams(1, 20), null, null));
        Valid(validator, new ListPaymentsQuery(
            new PaginationParams(1, 20), Guid.NewGuid(), null));

        Invalid(validator, new ListPaymentsQuery(
            new PaginationParams(0, 20), null, null), "Paging.Page");
        Invalid(validator, new ListPaymentsQuery(
            new PaginationParams(1, 101), null, null), "Paging.PageSize");
        Invalid(validator, new ListPaymentsQuery(
            new PaginationParams(1, 20), Guid.Empty, null), "PayableId");
        Invalid(validator, new ListPaymentsQuery(
            new PaginationParams(1, 20), null, Guid.Empty), "ReceivableId");
    }

    [Fact]
    public void GetSettlementById_Valid_And_Invalid()
    {
        var validator = new GetSettlementByIdQueryValidator();
        Valid(validator, new GetSettlementByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetSettlementByIdQuery(Guid.Empty), "SettlementId");
    }

    [Fact]
    public void ListSettlements_Valid_And_Invalid()
    {
        var validator = new ListSettlementsQueryValidator();
        Valid(validator, new ListSettlementsQuery(new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListSettlementsQuery(
            new PaginationParams(1, 20), Settlement.Completed, "BANK", true));

        Invalid(validator, new ListSettlementsQuery(
            new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListSettlementsQuery(
            new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListSettlementsQuery(
            new PaginationParams(1, 20), "WRONG", null, null), "Status");
        Invalid(validator, new ListSettlementsQuery(
            new PaginationParams(1, 20), null, new string('M', 65), null), "Method");
    }

    [Fact]
    public void GetBankAccountById_Valid_And_Invalid()
    {
        var validator = new GetBankAccountByIdQueryValidator();
        Valid(validator, new GetBankAccountByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetBankAccountByIdQuery(Guid.Empty), "BankAccountId");
    }

    [Fact]
    public void ListBankAccounts_Valid_And_Invalid()
    {
        var validator = new ListBankAccountsQueryValidator();
        Valid(validator, new ListBankAccountsQuery(new PaginationParams(1, 20), null));
        Valid(validator, new ListBankAccountsQuery(
            new PaginationParams(1, 20), BankAccount.Active));

        Invalid(validator, new ListBankAccountsQuery(
            new PaginationParams(0, 20), null), "Paging.Page");
        Invalid(validator, new ListBankAccountsQuery(
            new PaginationParams(1, 101), null), "Paging.PageSize");
        Invalid(validator, new ListBankAccountsQuery(
            new PaginationParams(1, 20), "WRONG"), "Status");
    }

    [Fact]
    public void GetBudgetById_Valid_And_Invalid()
    {
        var validator = new GetBudgetByIdQueryValidator();
        Valid(validator, new GetBudgetByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetBudgetByIdQuery(Guid.Empty), "BudgetId");
    }

    [Fact]
    public void ListBudgets_Valid_And_Invalid()
    {
        var validator = new ListBudgetsQueryValidator();
        Valid(validator, new ListBudgetsQuery(new PaginationParams(1, 20), null, null, null));
        Valid(validator, new ListBudgetsQuery(
            new PaginationParams(1, 20), "FY26", "PROCUREMENT", Budget.Draft));

        Invalid(validator, new ListBudgetsQuery(
            new PaginationParams(0, 20), null, null, null), "Paging.Page");
        Invalid(validator, new ListBudgetsQuery(
            new PaginationParams(1, 101), null, null, null), "Paging.PageSize");
        Invalid(validator, new ListBudgetsQuery(
            new PaginationParams(1, 20), new string('F', 33), null, null), "FiscalYear");
        Invalid(validator, new ListBudgetsQuery(
            new PaginationParams(1, 20), null, new string('M', 65), null), "Module");
        Invalid(validator, new ListBudgetsQuery(
            new PaginationParams(1, 20), null, null, "WRONG"), "Status");
    }
}
