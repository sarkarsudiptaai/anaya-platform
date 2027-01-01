using System.Text.Json;
using Anaya.Identity.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Admin web-driven client setup (2027-01-01): the storefront discovers
/// its tenant/store from here instead of a hand-edited .env.local.
/// Admin saves the config in Administration → Clients setup (platform
/// settings, category CLIENTS, key clients.storefront — audited,
/// permission-gated writes). This anonymous read returns ONLY the
/// enabled storefront's public routing ids + display name; no secrets.
/// Multi-tenant hosting: pass ?tenantId= to select; without it the most
/// recently updated enabled config wins (single-shop local default).
/// </summary>
[Route("api/storefront")]
[AllowAnonymous]
public sealed class StorefrontConfigController(IIdentityDbContext db) : ControllerBase
{
    public sealed record StorefrontConfigDto(
        bool Enabled, Guid TenantId, Guid StoreId, string StoreName);

    [HttpGet("config")]
    public async Task<ActionResult<StorefrontConfigDto>> Config(
        [FromQuery] Guid? tenantId, CancellationToken ct)
    {
        var rows = await db.TenantSettings.IgnoreQueryFilters()
            .Where(s => s.Key == "clients.storefront" && s.StoreId == null
                        && (tenantId == null || s.TenantId == tenantId))
            .OrderByDescending(s => s.UpdatedAt)
            .ToListAsync(ct);
        foreach (var row in rows)
        {
            try
            {
                using var doc = JsonDocument.Parse(row.Value);
                var root = doc.RootElement;
                var enabled = root.TryGetProperty("enabled", out var e)
                              && e.ValueKind == JsonValueKind.True;
                if (!enabled) continue;
                if (!root.TryGetProperty("storeId", out var sid)
                    || !Guid.TryParse(sid.GetString(), out var storeId)
                    || storeId == Guid.Empty) continue;
                var name = root.TryGetProperty("storeName", out var n)
                    ? n.GetString() : null;
                return Ok(new StorefrontConfigDto(
                    true, row.TenantId, storeId,
                    string.IsNullOrWhiteSpace(name) ? "Anaya Store" : name.Trim()));
            }
            catch (JsonException) { /* malformed setting: treat as unset */ }
        }
        return StatusCode(StatusCodes.Status404NotFound, new
        {
            code = "NOT_CONFIGURED",
            message = "Storefront is not set up yet. An admin can enable it in Administration → Clients setup.",
        });
    }
}
