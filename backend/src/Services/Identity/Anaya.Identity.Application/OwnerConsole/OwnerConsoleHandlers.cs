using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.OwnerConsole;

/// <summary>
/// Platform owner console (2027-01-02 GTM slice): list/detail ALL tenants,
/// activate/suspend any tenant, assign plan/trial/billing status, and manual
/// billing invoices (create/list/issue/mark-paid/void). Every endpoint is
/// gated by the platform.owner permission at the controller — that code is
/// NOT in the tenant permission catalog, so no tenant OWNER holds it.
/// Billing is manual record-keeping only: no payment vendor, no checkout.
/// </summary>

public sealed record OwnerTenantDto(
    Guid Id, string Code, string Name, string? Subdomain, string Status,
    string PlanCode, DateTimeOffset? TrialEndsAt, string BillingStatus,
    long UserCount, long StoreCount, long OpenInvoiceCount, decimal OpenInvoiceAmount,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static OwnerTenantDto From(Tenant t, long users = 0, long stores = 0,
        long openInvoices = 0, decimal openAmount = 0) =>
        new(t.Id, t.Code, t.Name, t.Subdomain, t.Status, t.PlanCode, t.TrialEndsAt,
            t.BillingStatus, users, stores, openInvoices, openAmount,
            t.CreatedAt, t.UpdatedAt, t.Version);
}

public sealed record BillingInvoiceDto(
    Guid Id, Guid TenantId, string InvoiceNumber, string PlanCode,
    DateOnly PeriodStart, DateOnly PeriodEnd, decimal Amount, string Currency,
    string Status, DateTimeOffset? IssuedAt, DateTimeOffset? PaidAt,
    string? PaymentReference, string? Notes, DateTimeOffset CreatedAt, int Version)
{
    public static BillingInvoiceDto From(TenantBillingInvoice i) =>
        new(i.Id, i.TenantId, i.InvoiceNumber, i.PlanCode, i.PeriodStart, i.PeriodEnd,
            i.Amount, i.Currency, i.Status, i.IssuedAt, i.PaidAt, i.PaymentReference,
            i.Notes, i.CreatedAt, i.Version);
}

// ---------- Tenant list / detail ----------

public sealed record ListOwnerTenantsQuery(PaginationParams Paging, string? Status, string? Search)
    : IQuery<PagedResult<OwnerTenantDto>>;

public sealed class ListOwnerTenantsQueryValidator : AbstractValidator<ListOwnerTenantsQuery>
{
    public ListOwnerTenantsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListOwnerTenantsQueryHandler(IIdentityDbContext db)
    : IRequestHandler<ListOwnerTenantsQuery, Result<PagedResult<OwnerTenantDto>>>
{
    public async Task<Result<PagedResult<OwnerTenantDto>>> Handle(ListOwnerTenantsQuery q, CancellationToken ct)
    {
        var query = db.Tenants.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            var status = q.Status.Trim().ToUpperInvariant();
            query = query.Where(t => t.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim().ToLower();
            query = query.Where(t => t.Code.ToLower().Contains(term) || t.Name.ToLower().Contains(term));
        }
        var total = await query.LongCountAsync(ct);
        var page = await query.OrderBy(t => t.CreatedAt)
            .Skip((q.Paging.NormalizedPage - 1) * q.Paging.NormalizedPageSize)
            .Take(q.Paging.NormalizedPageSize).ToListAsync(ct);
        var ids = page.Select(t => t.Id).ToList();
        // Cross-tenant counts: bypass the tenant query filter deliberately —
        // this handler only runs behind platform.owner.
        var users = await db.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => ids.Contains(u.TenantId)).GroupBy(u => u.TenantId)
            .Select(g => new { g.Key, Count = g.LongCount() }).ToListAsync(ct);
        var stores = await db.Stores.IgnoreQueryFilters().AsNoTracking()
            .Where(s => ids.Contains(s.TenantId)).GroupBy(s => s.TenantId)
            .Select(g => new { g.Key, Count = g.LongCount() }).ToListAsync(ct);
        var open = await db.TenantBillingInvoices.AsNoTracking()
            .Where(i => ids.Contains(i.TenantId) && i.Status == TenantBillingInvoice.Issued)
            .GroupBy(i => i.TenantId)
            .Select(g => new { g.Key, Count = g.LongCount(), Amount = g.Sum(i => i.Amount) })
            .ToListAsync(ct);
        var items = page.Select(t => OwnerTenantDto.From(t,
            users.FirstOrDefault(x => x.Key == t.Id)?.Count ?? 0,
            stores.FirstOrDefault(x => x.Key == t.Id)?.Count ?? 0,
            open.FirstOrDefault(x => x.Key == t.Id)?.Count ?? 0,
            open.FirstOrDefault(x => x.Key == t.Id)?.Amount ?? 0)).ToList();
        return Result<PagedResult<OwnerTenantDto>>.Success(
            new PagedResult<OwnerTenantDto>(items, q.Paging.NormalizedPage, q.Paging.NormalizedPageSize, total));
    }
}

public sealed record GetOwnerTenantQuery(Guid TenantId) : IQuery<OwnerTenantDto>;

public sealed class GetOwnerTenantQueryHandler(IIdentityDbContext db)
    : IRequestHandler<GetOwnerTenantQuery, Result<OwnerTenantDto>>
{
    public async Task<Result<OwnerTenantDto>> Handle(GetOwnerTenantQuery q, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == q.TenantId, ct);
        if (tenant is null) return Result<OwnerTenantDto>.Failure(Errors.NotFound($"Tenant {q.TenantId}"));
        var users = await db.Users.IgnoreQueryFilters().LongCountAsync(u => u.TenantId == q.TenantId, ct);
        var stores = await db.Stores.IgnoreQueryFilters().LongCountAsync(s => s.TenantId == q.TenantId, ct);
        var open = db.TenantBillingInvoices.Where(i => i.TenantId == q.TenantId && i.Status == TenantBillingInvoice.Issued);
        return Result<OwnerTenantDto>.Success(OwnerTenantDto.From(tenant, users, stores,
            await open.LongCountAsync(ct), await open.SumAsync(i => (decimal?)i.Amount, ct) ?? 0));
    }
}

// ---------- Lifecycle + plan ----------

public sealed record SetOwnerTenantStatusCommand(Guid TenantId, bool Activate) : ICommand<OwnerTenantDto>;

public sealed class SetOwnerTenantStatusCommandHandler(IIdentityDbContext db)
    : IRequestHandler<SetOwnerTenantStatusCommand, Result<OwnerTenantDto>>
{
    public async Task<Result<OwnerTenantDto>> Handle(SetOwnerTenantStatusCommand cmd, CancellationToken ct)
    {
        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == cmd.TenantId, ct);
        if (tenant is null) return Result<OwnerTenantDto>.Failure(Errors.NotFound($"Tenant {cmd.TenantId}"));
        if (cmd.Activate) tenant.Activate(); else tenant.Suspend();
        await db.SaveChangesAsync(ct);
        return Result<OwnerTenantDto>.Success(OwnerTenantDto.From(tenant));
    }
}

public sealed record SetTenantPlanCommand(
    Guid TenantId, string PlanCode, DateTimeOffset? TrialEndsAt, string BillingStatus)
    : ICommand<OwnerTenantDto>;

public sealed class SetTenantPlanCommandValidator : AbstractValidator<SetTenantPlanCommand>
{
    public SetTenantPlanCommandValidator()
    {
        RuleFor(x => x.TenantId).NotEmpty();
        RuleFor(x => x.PlanCode).NotEmpty().MaximumLength(40);
        RuleFor(x => x.BillingStatus).NotEmpty().MaximumLength(20);
    }
}

public sealed class SetTenantPlanCommandHandler(IIdentityDbContext db)
    : IRequestHandler<SetTenantPlanCommand, Result<OwnerTenantDto>>
{
    public async Task<Result<OwnerTenantDto>> Handle(SetTenantPlanCommand cmd, CancellationToken ct)
    {
        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == cmd.TenantId, ct);
        if (tenant is null) return Result<OwnerTenantDto>.Failure(Errors.NotFound($"Tenant {cmd.TenantId}"));
        var result = tenant.SetPlan(cmd.PlanCode, cmd.TrialEndsAt, cmd.BillingStatus);
        if (result.IsFailure) return Result<OwnerTenantDto>.Failure(result.Error!);
        await db.SaveChangesAsync(ct);
        return Result<OwnerTenantDto>.Success(OwnerTenantDto.From(tenant));
    }
}

// ---------- Manual billing invoices ----------

public sealed record CreateBillingInvoiceCommand(
    Guid TenantId, string InvoiceNumber, string PlanCode,
    DateOnly PeriodStart, DateOnly PeriodEnd, decimal Amount,
    string? Currency, string? Notes, bool IssueNow, Guid? ActorId)
    : ICommand<BillingInvoiceDto>;

public sealed class CreateBillingInvoiceCommandValidator : AbstractValidator<CreateBillingInvoiceCommand>
{
    public CreateBillingInvoiceCommandValidator()
    {
        RuleFor(x => x.TenantId).NotEmpty();
        RuleFor(x => x.InvoiceNumber).NotEmpty().MaximumLength(60);
        RuleFor(x => x.PlanCode).NotEmpty().MaximumLength(40);
        RuleFor(x => x.Amount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Currency).MaximumLength(3).When(x => x.Currency is not null);
    }
}

public sealed class CreateBillingInvoiceCommandHandler(IIdentityDbContext db)
    : IRequestHandler<CreateBillingInvoiceCommand, Result<BillingInvoiceDto>>
{
    public async Task<Result<BillingInvoiceDto>> Handle(CreateBillingInvoiceCommand cmd, CancellationToken ct)
    {
        if (!await db.Tenants.AnyAsync(t => t.Id == cmd.TenantId, ct))
            return Result<BillingInvoiceDto>.Failure(Errors.NotFound($"Tenant {cmd.TenantId}"));
        if (await db.TenantBillingInvoices.AnyAsync(i => i.InvoiceNumber == cmd.InvoiceNumber.Trim(), ct))
            return Result<BillingInvoiceDto>.Failure(
                Errors.Conflict($"Invoice number '{cmd.InvoiceNumber}' already exists."));
        var created = TenantBillingInvoice.Create(cmd.TenantId, cmd.InvoiceNumber, cmd.PlanCode,
            cmd.PeriodStart, cmd.PeriodEnd, cmd.Amount, cmd.Currency, cmd.Notes, cmd.IssueNow, cmd.ActorId);
        if (created.IsFailure) return Result<BillingInvoiceDto>.Failure(created.Error!);
        db.TenantBillingInvoices.Add(created.Value!);
        await db.SaveChangesAsync(ct);
        return Result<BillingInvoiceDto>.Success(BillingInvoiceDto.From(created.Value!));
    }
}

public sealed record ListBillingInvoicesQuery(Guid? TenantId, string? Status, PaginationParams Paging)
    : IQuery<PagedResult<BillingInvoiceDto>>;

public sealed class ListBillingInvoicesQueryHandler(IIdentityDbContext db)
    : IRequestHandler<ListBillingInvoicesQuery, Result<PagedResult<BillingInvoiceDto>>>
{
    public async Task<Result<PagedResult<BillingInvoiceDto>>> Handle(ListBillingInvoicesQuery q, CancellationToken ct)
    {
        var query = db.TenantBillingInvoices.AsNoTracking();
        if (q.TenantId is { } tenantId) query = query.Where(i => i.TenantId == tenantId);
        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            var status = q.Status.Trim().ToUpperInvariant();
            query = query.Where(i => i.Status == status);
        }
        var total = await query.LongCountAsync(ct);
        var items = await query.OrderByDescending(i => i.CreatedAt)
            .Skip((q.Paging.NormalizedPage - 1) * q.Paging.NormalizedPageSize)
            .Take(q.Paging.NormalizedPageSize).ToListAsync(ct);
        return Result<PagedResult<BillingInvoiceDto>>.Success(new PagedResult<BillingInvoiceDto>(
            items.Select(BillingInvoiceDto.From).ToList(),
            q.Paging.NormalizedPage, q.Paging.NormalizedPageSize, total));
    }
}

public sealed record BillingInvoiceActionCommand(Guid InvoiceId, string Action, string? PaymentReference, Guid? ActorId)
    : ICommand<BillingInvoiceDto>;

public sealed class BillingInvoiceActionCommandHandler(IIdentityDbContext db)
    : IRequestHandler<BillingInvoiceActionCommand, Result<BillingInvoiceDto>>
{
    public async Task<Result<BillingInvoiceDto>> Handle(BillingInvoiceActionCommand cmd, CancellationToken ct)
    {
        var invoice = await db.TenantBillingInvoices.FirstOrDefaultAsync(i => i.Id == cmd.InvoiceId, ct);
        if (invoice is null)
            return Result<BillingInvoiceDto>.Failure(Errors.NotFound($"Billing invoice {cmd.InvoiceId}"));
        var result = cmd.Action.Trim().ToLowerInvariant() switch
        {
            "issue" => invoice.Issue(cmd.ActorId),
            "mark-paid" => invoice.MarkPaid(cmd.PaymentReference, cmd.ActorId),
            "void" => invoice.VoidInvoice(cmd.ActorId),
            _ => Result.Failure(Errors.Validation("Action must be issue, mark-paid or void.")),
        };
        if (result.IsFailure) return Result<BillingInvoiceDto>.Failure(result.Error!);
        // Marking paid also flips the tenant billing status to ACTIVE when it
        // was PAST_DUE/TRIAL — manual bookkeeping, still no vendor call.
        if (cmd.Action.Equals("mark-paid", StringComparison.OrdinalIgnoreCase))
        {
            var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == invoice.TenantId, ct);
            if (tenant is not null && tenant.BillingStatus is Tenant.BillingPastDue or Tenant.BillingTrial)
                tenant.SetPlan(invoice.PlanCode, tenant.TrialEndsAt, Tenant.BillingActive);
        }
        await db.SaveChangesAsync(ct);
        return Result<BillingInvoiceDto>.Success(BillingInvoiceDto.From(invoice));
    }
}
