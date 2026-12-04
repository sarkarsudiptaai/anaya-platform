using Anaya.Integration.Domain;

namespace Anaya.Integration.Application;

public sealed record CreateIntegrationConfigRequest(Guid ExternalSystemId,
    string ConfigKey, string? ConfigValue, bool IsSecret);

public sealed record UpdateIntegrationConfigRequest(string? ConfigValue,
    bool IsSecret);

public sealed record IntegrationConfigResponse(Guid Id, Guid ExternalSystemId,
    string ConfigKey, string? ConfigValue, bool IsSecret,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static IntegrationConfigResponse From(IntegrationConfig c) => new(c.Id,
        c.ExternalSystemId, c.ConfigKey, c.ConfigValue, c.IsSecret,
        c.CreatedAt, c.UpdatedAt, c.Version);
}
