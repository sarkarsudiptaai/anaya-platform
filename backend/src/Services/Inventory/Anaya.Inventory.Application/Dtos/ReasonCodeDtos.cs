using Anaya.Inventory.Domain;

namespace Anaya.Inventory.Application;

public sealed record CreateReasonCodeRequest(string Code, string Category, string? Description);

public sealed record UpdateReasonCodeRequest(string? Description);

public sealed record ReasonCodeResponse(Guid Id, string Code, string Category,
    string? Description, DateTimeOffset CreatedAt)
{
    public static ReasonCodeResponse From(ReasonCode e) => new(e.Id, e.Code, e.Category,
        e.Description, e.CreatedAt);
}
