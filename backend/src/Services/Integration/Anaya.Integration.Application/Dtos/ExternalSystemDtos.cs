using Anaya.Integration.Domain;

namespace Anaya.Integration.Application;

public sealed record CreateExternalSystemRequest(string Code, string Name,
    string SystemType, string? BaseUrl);

public sealed record UpdateExternalSystemRequest(string Name, string? BaseUrl);

public sealed record ExternalSystemResponse(Guid Id, string Code, string Name,
    string SystemType, string? BaseUrl, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ExternalSystemResponse From(ExternalSystem e) => new(e.Id, e.Code,
        e.Name, e.SystemType, e.BaseUrl, e.Status, e.CreatedAt, e.UpdatedAt,
        e.Version);
}
