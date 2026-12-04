using Anaya.Finance.Domain;

namespace Anaya.Finance.Application;

public sealed record CreateGlAccountRequest(string Code, string Name, string AccountType,
    Guid? ParentId);

public sealed record UpdateGlAccountRequest(string Name);

public sealed record GlAccountResponse(Guid Id, string Code, string Name, string AccountType,
    Guid? ParentId, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static GlAccountResponse From(GlAccount e) => new(e.Id, e.Code, e.Name,
        e.AccountType, e.ParentId, e.Status, e.CreatedAt, e.UpdatedAt, e.Version);
}
