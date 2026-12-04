using Anaya.Shared.Kernel;

namespace Anaya.Integration.Domain;

/// <summary>
/// Configuration for one external system. The config key is the setting
/// name (unique per system, per tenant) and never changes after creation;
/// the value and the secret flag are the editable fields. The value is
/// caller-owned text — the Domain never parses it (the Customer
/// address-JSON precedent): it may be a plain value or a JSON document,
/// and for a secret it is a SECRET REFERENCE only (e.g. a vault path),
/// never the raw secret value, per the DDL comment. Nothing in this
/// platform stores a raw vendor secret.
/// </summary>
public sealed class IntegrationConfig : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid ExternalSystemId { get; private set; }
    public string ConfigKey { get; private set; } = string.Empty;
    public string? ConfigValue { get; private set; }
    public bool IsSecret { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private IntegrationConfig()
    {
    }

    private IntegrationConfig(Guid externalSystemId, string configKey,
        string? configValue, bool isSecret)
    {
        Id = Guid.NewGuid();
        ExternalSystemId = externalSystemId;
        ConfigKey = configKey;
        ConfigValue = configValue;
        IsSecret = isSecret;
    }

    public static Result<IntegrationConfig> Create(Guid externalSystemId,
        string configKey, string? configValue, bool isSecret)
    {
        if (externalSystemId == Guid.Empty)
        {
            return Result<IntegrationConfig>.Failure(Errors.Validation(
                "ExternalSystemId is required."));
        }

        if (string.IsNullOrWhiteSpace(configKey))
        {
            return Result<IntegrationConfig>.Failure(Errors.Validation(
                "ConfigKey is required."));
        }

        return Result<IntegrationConfig>.Success(new IntegrationConfig(
            externalSystemId, configKey.Trim(), configValue, isSecret));
    }

    /// <summary>Only the value and the secret flag change; the key is the identity.</summary>
    public Result Update(string? configValue, bool isSecret)
    {
        ConfigValue = configValue;
        IsSecret = isSecret;
        return Result.Success();
    }
}
