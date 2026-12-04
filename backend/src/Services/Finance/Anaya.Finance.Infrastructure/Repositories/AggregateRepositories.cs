using Anaya.Finance.Application.Repositories;
using Anaya.Finance.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Finance.Infrastructure.Repositories;

/// <summary>Aggregate repository for GlAccounts.</summary>
public sealed class GlAccountRepository : EfRepository<GlAccount>, IGlAccountRepository
{
    public GlAccountRepository(FinanceDbContext db)
        : base(db)
    {
    }

    /// <summary>Code is unique per tenant; the handler checks it before insert.</summary>
    public async Task<GlAccount?> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        return await Set.FirstOrDefaultAsync(a => a.Code == code, ct);
    }
}

/// <summary>Aggregate repository for JournalEntries.</summary>
public sealed class JournalEntryRepository : EfRepository<JournalEntry>, IJournalEntryRepository
{
    public JournalEntryRepository(FinanceDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for JournalLines.</summary>
public sealed class JournalLineRepository : EfRepository<JournalLine>, IJournalLineRepository
{
    public JournalLineRepository(FinanceDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for Payables.</summary>
public sealed class PayableRepository : EfRepository<Payable>, IPayableRepository
{
    public PayableRepository(FinanceDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for Receivables.</summary>
public sealed class ReceivableRepository : EfRepository<Receivable>, IReceivableRepository
{
    public ReceivableRepository(FinanceDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for Payments.</summary>
public sealed class PaymentRepository : EfRepository<Payment>, IPaymentRepository
{
    public PaymentRepository(FinanceDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for Settlements.</summary>
public sealed class SettlementRepository : EfRepository<Settlement>, ISettlementRepository
{
    public SettlementRepository(FinanceDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for BankAccounts.</summary>
public sealed class BankAccountRepository : EfRepository<BankAccount>, IBankAccountRepository
{
    public BankAccountRepository(FinanceDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for Budgets.</summary>
public sealed class BudgetRepository : EfRepository<Budget>, IBudgetRepository
{
    public BudgetRepository(FinanceDbContext db)
        : base(db)
    {
    }
}
