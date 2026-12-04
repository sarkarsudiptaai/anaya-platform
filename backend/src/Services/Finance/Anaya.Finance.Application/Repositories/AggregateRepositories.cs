using Anaya.Finance.Domain;

namespace Anaya.Finance.Application.Repositories;

public interface IGlAccountRepository : IRepository<GlAccount>
{
    /// <summary>Code is unique per tenant; the handler checks it before insert.</summary>
    Task<GlAccount?> GetByCodeAsync(string code, CancellationToken ct = default);
}

public interface IJournalEntryRepository : IRepository<JournalEntry>
{
}

public interface IJournalLineRepository : IRepository<JournalLine>
{
}

public interface IPayableRepository : IRepository<Payable>
{
}

public interface IReceivableRepository : IRepository<Receivable>
{
}

public interface IPaymentRepository : IRepository<Payment>
{
}

public interface ISettlementRepository : IRepository<Settlement>
{
}

public interface IBankAccountRepository : IRepository<BankAccount>
{
}

public interface IBudgetRepository : IRepository<Budget>
{
}
