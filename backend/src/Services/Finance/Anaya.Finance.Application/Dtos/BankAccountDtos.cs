using Anaya.Finance.Domain;

namespace Anaya.Finance.Application;

public sealed record CreateBankAccountRequest(string BankName, string AccountNumberMasked,
    string? Ifsc);

public sealed record UpdateBankAccountRequest(string BankName, string AccountNumberMasked,
    string? Ifsc);

public sealed record BankAccountResponse(Guid Id, string BankName, string AccountNumberMasked,
    string? Ifsc, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static BankAccountResponse From(BankAccount e) => new(e.Id, e.BankName,
        e.AccountNumberMasked, e.Ifsc, e.Status, e.CreatedAt, e.UpdatedAt, e.Version);
}
