using System.Security.Claims;
using Anaya.Identity.Application.OwnerConsole;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Platform owner console (2027-01-02 GTM slice) — ALL tenants, lifecycle,
/// plan/trial, manual billing. Gated by platform.owner, which is NOT in the
/// tenant permission catalog (no tenant OWNER holds it; grant only in the
/// platform-operator tenant — docs/OWNER_CONSOLE.md). Billing is manual
/// record-keeping; no payment vendor is called.
/// Gateway path: /identity/api/owner/...
/// </summary>
[Route("api/owner")]
[RequirePermission("platform.owner")]
public sealed class OwnerConsoleController(ISender sender) : ApiControllerBase
{
    private Guid? ActorId => Guid.TryParse(
        User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value,
        out var id) ? id : null;

    public sealed record SetPlanRequest(string PlanCode, DateTimeOffset? TrialEndsAt, string BillingStatus);
    public sealed record CreateInvoiceRequest(
        Guid TenantId, string InvoiceNumber, string PlanCode,
        DateOnly PeriodStart, DateOnly PeriodEnd, decimal Amount,
        string? Currency, string? Notes, bool IssueNow = true);
    public sealed record MarkPaidRequest(string? PaymentReference);

    [HttpGet("tenants")]
    public async Task<ActionResult<PagedResult<OwnerTenantDto>>> Tenants(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null, [FromQuery] string? search = null,
        CancellationToken ct = default)
        => ToActionResult(await sender.Send(
            new ListOwnerTenantsQuery(new PaginationParams(page, pageSize), status, search), ct));

    [HttpGet("tenants/{id:guid}")]
    public async Task<ActionResult<OwnerTenantDto>> Tenant(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(new GetOwnerTenantQuery(id), ct));

    [HttpPost("tenants/{id:guid}/activate")]
    public async Task<ActionResult<OwnerTenantDto>> Activate(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(new SetOwnerTenantStatusCommand(id, true), ct));

    [HttpPost("tenants/{id:guid}/suspend")]
    public async Task<ActionResult<OwnerTenantDto>> Suspend(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(new SetOwnerTenantStatusCommand(id, false), ct));

    [HttpPut("tenants/{id:guid}/plan")]
    public async Task<ActionResult<OwnerTenantDto>> SetPlan(
        Guid id, [FromBody] SetPlanRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(
            new SetTenantPlanCommand(id, r.PlanCode, r.TrialEndsAt, r.BillingStatus), ct));

    [HttpGet("billing/invoices")]
    public async Task<ActionResult<PagedResult<BillingInvoiceDto>>> Invoices(
        [FromQuery] Guid? tenantId = null, [FromQuery] string? status = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => ToActionResult(await sender.Send(
            new ListBillingInvoicesQuery(tenantId, status, new PaginationParams(page, pageSize)), ct));

    [HttpPost("billing/invoices")]
    public async Task<ActionResult<BillingInvoiceDto>> CreateInvoice(
        [FromBody] CreateInvoiceRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new CreateBillingInvoiceCommand(
            r.TenantId, r.InvoiceNumber, r.PlanCode, r.PeriodStart, r.PeriodEnd,
            r.Amount, r.Currency, r.Notes, r.IssueNow, ActorId), ct));

    [HttpPost("billing/invoices/{id:guid}/issue")]
    public async Task<ActionResult<BillingInvoiceDto>> Issue(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(
            new BillingInvoiceActionCommand(id, "issue", null, ActorId), ct));

    /// <summary>Manual mark-paid (money received outside the platform).</summary>
    [HttpPost("billing/invoices/{id:guid}/mark-paid")]
    public async Task<ActionResult<BillingInvoiceDto>> MarkPaid(
        Guid id, [FromBody] MarkPaidRequest? r, CancellationToken ct)
        => ToActionResult(await sender.Send(
            new BillingInvoiceActionCommand(id, "mark-paid", r?.PaymentReference, ActorId), ct));

    [HttpPost("billing/invoices/{id:guid}/void")]
    public async Task<ActionResult<BillingInvoiceDto>> Void(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(
            new BillingInvoiceActionCommand(id, "void", null, ActorId), ct));
}
