namespace Anaya.Shared.Kernel;

public interface ITenantProvider
{
    Guid TenantId { get; }
}

/// <summary>
/// A tenant provider a background worker can re-point at the tenant of the
/// event it is handling. A worker scope has no HTTP request, so the
/// claim/default path would silently stamp the default tenant on everything
/// the worker writes (outbox rows included). The worker sets
/// <see cref="OverrideTenantId"/> from the event immediately after
/// <c>CreateScope()</c> and before resolving its handler; the override lives
/// only in that scope and can never leak across messages. The Api's
/// HttpContextTenantProvider implements this (Inventory's copy is the
/// reference, added 2026-12-04); services without consumers do not need it.
/// </summary>
public interface IOverrideableTenantProvider : ITenantProvider
{
    Guid? OverrideTenantId { get; set; }
}

/// <summary>
/// Fixed tenant for local development, tests and single-tenant runs.
/// The header-based provider (reads X-Tenant-Id from the request) lives in the
/// Api project, where Microsoft.AspNetCore.Http.Abstractions is available;
/// the kernel stays dependency-free.
/// </summary>
public sealed class FixedTenantProvider(Guid tenantId) : ITenantProvider
{
    public Guid TenantId => tenantId;
}
