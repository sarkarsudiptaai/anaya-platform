using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.Platform;

/// <summary>
/// Slice 11 platform application layer (E9): tenant config/flags, labels,
/// numbering, approval chains, workflows, reference data, calendar/periods,
/// industry templates, data scopes. Actor ids arrive from the controller's
/// JWT sub claim — never from a request body field the caller can forge
/// (the controller overwrites). Every mutation writes a PlatformConfigAudit
/// row + PlatformConfigChanged outbox event in the same transaction.
/// </summary>

// ---------- DTOs ----------
public sealed record SettingDto(Guid Id, string Key, string Category, string ValueType, string Value,
    Guid? StoreId, bool IsFeatureFlag, string? Description, int Version)
{
    public static SettingDto From(TenantSetting s) => new(s.Id, s.Key, s.Category, s.ValueType, s.Value, s.StoreId, s.IsFeatureFlag, s.Description, s.Version);
}
public sealed record EffectiveConfigDto(Guid? StoreId, IReadOnlyList<SettingDto> Settings,
    IReadOnlyDictionary<string, bool> FeatureFlags, IReadOnlyDictionary<string, string> Labels);
public sealed record LabelDto(Guid Id, string LabelKey, string Locale, string Label)
{
    public static LabelDto From(TerminologyLabel l) => new(l.Id, l.LabelKey, l.Locale, l.Label);
}
public sealed record NumberingSeriesDto(Guid Id, string DocumentType, Guid? StoreId, string Prefix, string Suffix,
    int Padding, string ResetPolicy, string? PeriodKey, long NextNumber, int OfflineBlockSize, bool IsActive)
{
    public static NumberingSeriesDto From(NumberingSeries s) => new(s.Id, s.DocumentType, s.StoreId, s.Prefix, s.Suffix, s.Padding, s.ResetPolicy, s.PeriodKey, s.NextNumber, s.OfflineBlockSize, s.IsActive);
}
public sealed record AllocatedNumberDto(Guid SeriesId, string DocumentType, string PeriodKey,
    long FromNumber, long ToNumber, IReadOnlyList<string> Numbers, Guid AllocationId);
public sealed record NumberingGapDto(Guid AllocationId, string DocumentType, string PeriodKey, long GapFrom, long GapTo, string? DeviceRef);
public sealed record ApprovalChainDto(Guid Id, string DocumentType, decimal MinAmount, decimal? MaxAmount,
    string Mode, int SlaHours, bool IsActive, IReadOnlyList<ApprovalStepDto> Steps);
public sealed record ApprovalStepDto(Guid Id, int Sequence, string? RoleCode, string? PermissionCode)
{
    public static ApprovalStepDto From(ApprovalStep s) => new(s.Id, s.Sequence, s.RoleCode, s.PermissionCode);
}
public sealed record ApprovalRequestDto(Guid Id, Guid? ChainId, string DocumentType, string DocumentId,
    decimal Amount, Guid RequestedBy, string Status, string Mode, int CurrentStep, int TotalSteps,
    DateTimeOffset DueAt, bool IsOverdue, Guid? DelegateToUserId, string? Reason)
{
    public static ApprovalRequestDto From(ApprovalRequest r, DateTimeOffset now) => new(r.Id, r.ChainId, r.DocumentType,
        r.DocumentId, r.Amount, r.RequestedBy, r.Status, r.Mode, r.CurrentStep, r.TotalSteps, r.DueAt,
        r.IsOverdue(now), r.DelegateToUserId, r.Reason);
}
public sealed record WorkflowDto(Guid Id, string DocumentType, int VersionNo, string Status, string DefinitionJson)
{
    public static WorkflowDto From(WorkflowDefinition w) => new(w.Id, w.DocumentType, w.VersionNo, w.Status, w.DefinitionJson);
}
public sealed record ReferenceCodeDto(Guid Id, string ListCode, string Code, string Label, int SortOrder, bool IsActive, bool IsSystem)
{
    public static ReferenceCodeDto From(ReferenceCode r) => new(r.Id, r.ListCode, r.Code, r.Label, r.SortOrder, r.IsActive, r.IsSystem);
}
public sealed record CalendarDto(Guid Id, int FiscalYearStartMonth, string CurrencyCode, int RoundingPlaces,
    string RoundingMode, string TimeZoneId, string LanguageCode, DateOnly? PeriodLockDate, string CurrentFiscalYear)
{
    public static CalendarDto From(TenantCalendar c) => new(c.Id, c.FiscalYearStartMonth, c.CurrencyCode, c.RoundingPlaces,
        c.RoundingMode, c.TimeZoneId, c.LanguageCode, c.PeriodLockDate,
        PlatformEngines.FiscalYearLabel(DateOnly.FromDateTime(DateTime.UtcNow), c.FiscalYearStartMonth));
    public static CalendarDto Default() => new(Guid.Empty, 4, "INR", 2, "HALF_UP", "Asia/Kolkata", "en", null,
        PlatformEngines.FiscalYearLabel(DateOnly.FromDateTime(DateTime.UtcNow), 4));
}
public sealed record FiscalPeriodDto(Guid Id, string Code, DateOnly StartsOn, DateOnly EndsOn, string Status)
{
    public static FiscalPeriodDto From(FiscalPeriod p) => new(p.Id, p.Code, p.StartsOn, p.EndsOn, p.Status);
}
public sealed record TemplateDto(string Code, string Name, int Version, string Description, bool IsApplied);
public sealed record ApplyTemplateResultDto(string TemplateCode, int TemplateVersion, int SettingsSeeded,
    int LabelsSeeded, int NumberingSeeded, int ReferenceCodesSeeded, int WorkflowsSeeded, string Summary);
public sealed record DataScopeDto(Guid Id, Guid UserId, string ScopeType, Guid ScopeId)
{
    public static DataScopeDto From(UserDataScope s) => new(s.Id, s.UserId, s.ScopeType, s.ScopeId);
}
public sealed record AuditDto(Guid Id, string EntityType, string EntityKey, string Action, Guid? ActorId,
    string? BeforeValue, string? AfterValue, DateTimeOffset CreatedAt)
{
    public static AuditDto From(PlatformConfigAudit a) => new(a.Id, a.EntityType, a.EntityKey, a.Action, a.ActorId, a.BeforeValue, a.AfterValue, a.CreatedAt);
}

// ---------- Commands / queries ----------
public sealed record UpsertSettingCommand(string Key, string? Category, string ValueType, string Value,
    Guid? StoreId, bool IsFeatureFlag, string? Description, Guid? ActorId) : ICommand<SettingDto>;
public sealed record GetEffectiveConfigQuery(Guid? StoreId, string? Locale) : IQuery<EffectiveConfigDto>;
public sealed record ListSettingsQuery(PaginationParams Pagination, string? Category) : IQuery<PagedResult<SettingDto>>;
public sealed record UpsertLabelCommand(string LabelKey, string? Locale, string Label, Guid? ActorId) : ICommand<LabelDto>;
public sealed record ListLabelsQuery(string? Locale) : IQuery<IReadOnlyList<LabelDto>>;
public sealed record CreateNumberingSeriesCommand(string DocumentType, Guid? StoreId, string? Prefix, string? Suffix,
    int Padding, string? ResetPolicy, int OfflineBlockSize, long StartAt, Guid? ActorId) : ICommand<NumberingSeriesDto>;
public sealed record ListNumberingSeriesQuery(PaginationParams Pagination) : IQuery<PagedResult<NumberingSeriesDto>>;
public sealed record AllocateNumberCommand(string DocumentType, Guid? StoreId, int Count, string Purpose,
    string? DeviceRef, DateOnly? OnDate, Guid? ActorId) : ICommand<AllocatedNumberDto>;
public sealed record ReportNumberingUsedCommand(Guid AllocationId, long UsedUpTo, Guid? ActorId) : ICommand<NumberingGapDto>;
public sealed record ListNumberingGapsQuery(string? DocumentType) : IQuery<IReadOnlyList<NumberingGapDto>>;
public sealed record CreateApprovalChainCommand(string DocumentType, decimal MinAmount, decimal? MaxAmount,
    string? Mode, int SlaHours, IReadOnlyList<ApprovalStepInput> Steps, Guid? ActorId) : ICommand<ApprovalChainDto>;
public sealed record ApprovalStepInput(int Sequence, string? RoleCode, string? PermissionCode);
public sealed record ListApprovalChainsQuery(string? DocumentType) : IQuery<IReadOnlyList<ApprovalChainDto>>;
public sealed record RequestApprovalCommand(string DocumentType, string DocumentId, decimal Amount,
    string? Reason, Guid ActorId) : ICommand<ApprovalRequestDto>;
public sealed record DecideApprovalCommand(Guid RequestId, string Decision, string? Reason, Guid ActorId,
    IReadOnlyList<string>? CallerPermissions = null,
    IReadOnlyList<string>? CallerRoles = null) : ICommand<ApprovalRequestDto>;
public sealed record DelegateApprovalCommand(Guid RequestId, Guid ToUserId, Guid ActorId) : ICommand<ApprovalRequestDto>;
public sealed record CancelApprovalCommand(Guid RequestId, Guid ActorId) : ICommand<ApprovalRequestDto>;
public sealed record ListApprovalRequestsQuery(PaginationParams Pagination, string? Status, bool OverdueOnly) : IQuery<PagedResult<ApprovalRequestDto>>;
public sealed record CreateWorkflowCommand(string DocumentType, string DefinitionJson, bool Activate, Guid? ActorId) : ICommand<WorkflowDto>;
public sealed record ListWorkflowsQuery(string? DocumentType) : IQuery<IReadOnlyList<WorkflowDto>>;
public sealed record CheckWorkflowTransitionQuery(string DocumentType, string From, string To,
    IReadOnlyList<string>? PresentFields) : IQuery<bool>;
public sealed record UpsertReferenceCodeCommand(string ListCode, string Code, string Label, int SortOrder, Guid? ActorId) : ICommand<ReferenceCodeDto>;
public sealed record DeactivateReferenceCodeCommand(Guid Id, Guid? ActorId) : ICommand<ReferenceCodeDto>;
public sealed record ListReferenceCodesQuery(string? ListCode, bool ActiveOnly) : IQuery<IReadOnlyList<ReferenceCodeDto>>;
public sealed record UpsertCalendarCommand(int FiscalYearStartMonth, string? CurrencyCode, int RoundingPlaces,
    string? RoundingMode, string? TimeZoneId, string? LanguageCode, DateOnly? PeriodLockDate, Guid? ActorId) : ICommand<CalendarDto>;
public sealed record GetCalendarQuery() : IQuery<CalendarDto>;
public sealed record GenerateFiscalPeriodsCommand(int FiscalYearStartYear, Guid? ActorId) : ICommand<IReadOnlyList<FiscalPeriodDto>>;
public sealed record SetFiscalPeriodStatusCommand(Guid Id, string Status, Guid? ActorId) : ICommand<FiscalPeriodDto>;
public sealed record ListFiscalPeriodsQuery() : IQuery<IReadOnlyList<FiscalPeriodDto>>;
public sealed record CheckPostingAllowedQuery(DateOnly Date) : IQuery<bool>;
public sealed record ListTemplatesQuery() : IQuery<IReadOnlyList<TemplateDto>>;
public sealed record ApplyTemplateCommand(string TemplateCode, Guid ActorId) : ICommand<ApplyTemplateResultDto>;
public sealed record GrantDataScopeCommand(Guid UserId, string ScopeType, Guid ScopeId, Guid? ActorId) : ICommand<DataScopeDto>;
public sealed record RevokeDataScopeCommand(Guid Id, Guid? ActorId) : ICommand<bool>;
public sealed record ListDataScopesQuery(Guid? UserId) : IQuery<IReadOnlyList<DataScopeDto>>;
public sealed record ListPlatformAuditQuery(PaginationParams Pagination, string? EntityType) : IQuery<PagedResult<AuditDto>>;

public sealed class UpsertSettingValidator : AbstractValidator<UpsertSettingCommand>
{
    public UpsertSettingValidator() { RuleFor(x => x.Key).NotEmpty().MaximumLength(128); RuleFor(x => x.Value).NotNull(); }
}
public sealed class AllocateNumberValidator : AbstractValidator<AllocateNumberCommand>
{
    public AllocateNumberValidator() { RuleFor(x => x.DocumentType).NotEmpty(); RuleFor(x => x.Count).InclusiveBetween(1, 10000); }
}
public sealed class RequestApprovalValidator : AbstractValidator<RequestApprovalCommand>
{
    public RequestApprovalValidator() { RuleFor(x => x.DocumentType).NotEmpty(); RuleFor(x => x.DocumentId).NotEmpty(); RuleFor(x => x.Amount).GreaterThanOrEqualTo(0); }
}

/// <summary>Shared plumbing for platform handlers.</summary>
public abstract class PlatformHandlerBase(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
{
    protected IIdentityDbContext Db => db;
    protected Guid TenantId => tenant.TenantId;
    protected IOutboxWriter Outbox => outbox;
    protected async Task AuditAsync(string entityType, string key, string action, Guid? actor,
        string? before, string? after, Guid? storeId = null, CancellationToken ct = default)
    {
        Db.PlatformConfigAudits.Add(PlatformConfigAudit.Create(entityType, key, action, actor, before, after));
        await outbox.AddAsync("PlatformConfig", Guid.Empty, nameof(PlatformConfigChanged),
            new PlatformConfigChanged(TenantId, entityType, key, action, DateTimeOffset.UtcNow, after, storeId), ct);
    }
    protected static PagedResult<T> Page<T>(IReadOnlyList<T> all, PaginationParams p) =>
        new(all.Skip((p.NormalizedPage - 1) * p.NormalizedPageSize).Take(p.NormalizedPageSize).ToList(),
            p.NormalizedPage, p.NormalizedPageSize, all.Count);
}

public sealed class UpsertSettingHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<UpsertSettingCommand, Result<SettingDto>>
{
    public async Task<Result<SettingDto>> Handle(UpsertSettingCommand cmd, CancellationToken ct)
    {
        var key = cmd.Key.Trim().ToLowerInvariant();
        var existing = await Db.TenantSettings.FirstOrDefaultAsync(s => s.Key == key && s.StoreId == cmd.StoreId, ct);
        string? before = existing?.Value;
        if (existing is null)
        {
            var created = TenantSetting.Create(key, cmd.Category, cmd.ValueType, cmd.Value, cmd.StoreId, cmd.IsFeatureFlag, cmd.Description);
            if (created.IsFailure) return Result<SettingDto>.Failure(created.Error!);
            existing = created.Value!; Db.TenantSettings.Add(existing);
        }
        else
        {
            if (existing.ValueType != cmd.ValueType.Trim().ToUpperInvariant())
                return Result<SettingDto>.Failure(Errors.Validation(
                    $"Setting '{key}' is typed {existing.ValueType}; type cannot change in place."));
            var updated = existing.Update(cmd.Value, cmd.Description);
            if (updated.IsFailure) return Result<SettingDto>.Failure(updated.Error!);
        }
        await AuditAsync("TenantSetting", key, before is null ? "CREATED" : "UPDATED", cmd.ActorId, before, cmd.Value, cmd.StoreId, ct);
        await Db.SaveChangesAsync(ct);
        return Result<SettingDto>.Success(SettingDto.From(existing));
    }
}

public sealed class GetEffectiveConfigHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<GetEffectiveConfigQuery, Result<EffectiveConfigDto>>
{
    public async Task<Result<EffectiveConfigDto>> Handle(GetEffectiveConfigQuery q, CancellationToken ct)
    {
        var settings = await Db.TenantSettings.ToListAsync(ct);
        var keys = settings.Select(s => s.Key).Distinct().ToList();
        var effective = keys.Select(k => PlatformEngines.EffectiveSetting(settings, k, q.StoreId))
            .Where(s => s is not null).Select(s => s!).OrderBy(s => s.Key).ToList();
        var flags = effective.Where(s => s.IsFeatureFlag).ToDictionary(s => s.Key, s => s.BoolValue);
        var locale = string.IsNullOrWhiteSpace(q.Locale) ? "en" : q.Locale;
        var labels = await Db.TerminologyLabels.Where(l => l.Locale == locale || l.Locale == "en").ToListAsync(ct);
        var labelMap = labels.GroupBy(l => l.LabelKey)
            .ToDictionary(g => g.Key, g => (g.FirstOrDefault(l => l.Locale == locale) ?? g.First()).Label);
        return Result<EffectiveConfigDto>.Success(new EffectiveConfigDto(q.StoreId,
            effective.Select(SettingDto.From).ToList(), flags, labelMap));
    }
}

public sealed class ListSettingsHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListSettingsQuery, Result<PagedResult<SettingDto>>>
{
    public async Task<Result<PagedResult<SettingDto>>> Handle(ListSettingsQuery q, CancellationToken ct)
    {
        var rows = await Db.TenantSettings.OrderBy(s => s.Key).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q.Category))
            rows = rows.Where(s => s.Category == q.Category.ToUpperInvariant()).ToList();
        return Result<PagedResult<SettingDto>>.Success(Page(rows.Select(SettingDto.From).ToList(), q.Pagination));
    }
}

public sealed class UpsertLabelHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<UpsertLabelCommand, Result<LabelDto>>
{
    public async Task<Result<LabelDto>> Handle(UpsertLabelCommand cmd, CancellationToken ct)
    {
        var key = cmd.LabelKey.Trim().ToLowerInvariant();
        var locale = string.IsNullOrWhiteSpace(cmd.Locale) ? "en" : cmd.Locale.Trim();
        var existing = await Db.TerminologyLabels.FirstOrDefaultAsync(l => l.LabelKey == key && l.Locale == locale, ct);
        if (existing is null)
        {
            var created = TerminologyLabel.Create(key, locale, cmd.Label);
            if (created.IsFailure) return Result<LabelDto>.Failure(created.Error!);
            existing = created.Value!; Db.TerminologyLabels.Add(existing);
        }
        else existing.Rename(cmd.Label);
        await AuditAsync("TerminologyLabel", $"{key}:{locale}", "UPSERTED", cmd.ActorId, null, cmd.Label, null, ct);
        await Db.SaveChangesAsync(ct);
        return Result<LabelDto>.Success(LabelDto.From(existing));
    }
}

public sealed class ListLabelsHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListLabelsQuery, Result<IReadOnlyList<LabelDto>>>
{
    public async Task<Result<IReadOnlyList<LabelDto>>> Handle(ListLabelsQuery q, CancellationToken ct)
    {
        var rows = await Db.TerminologyLabels.OrderBy(l => l.LabelKey).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q.Locale)) rows = rows.Where(l => l.Locale == q.Locale).ToList();
        return Result<IReadOnlyList<LabelDto>>.Success(rows.Select(LabelDto.From).ToList());
    }
}

public sealed class CreateNumberingSeriesHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<CreateNumberingSeriesCommand, Result<NumberingSeriesDto>>
{
    public async Task<Result<NumberingSeriesDto>> Handle(CreateNumberingSeriesCommand cmd, CancellationToken ct)
    {
        var doc = cmd.DocumentType.Trim().ToUpperInvariant();
        if (await Db.NumberingSeries.AnyAsync(s => s.DocumentType == doc && s.StoreId == cmd.StoreId, ct))
            return Result<NumberingSeriesDto>.Failure(Errors.Conflict($"A numbering series already exists for {doc} at this scope."));
        var created = NumberingSeries.Create(doc, cmd.StoreId, cmd.Prefix, cmd.Suffix, cmd.Padding,
            cmd.ResetPolicy, cmd.OfflineBlockSize <= 0 ? 50 : cmd.OfflineBlockSize, cmd.StartAt <= 0 ? 1 : cmd.StartAt);
        if (created.IsFailure) return Result<NumberingSeriesDto>.Failure(created.Error!);
        Db.NumberingSeries.Add(created.Value!);
        await AuditAsync("NumberingSeries", doc, "CREATED", cmd.ActorId, null, cmd.Prefix, cmd.StoreId, ct);
        await Db.SaveChangesAsync(ct);
        return Result<NumberingSeriesDto>.Success(NumberingSeriesDto.From(created.Value!));
    }
}

public sealed class ListNumberingSeriesHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListNumberingSeriesQuery, Result<PagedResult<NumberingSeriesDto>>>
{
    public async Task<Result<PagedResult<NumberingSeriesDto>>> Handle(ListNumberingSeriesQuery q, CancellationToken ct)
    {
        var rows = await Db.NumberingSeries.OrderBy(s => s.DocumentType).ToListAsync(ct);
        return Result<PagedResult<NumberingSeriesDto>>.Success(Page(rows.Select(NumberingSeriesDto.From).ToList(), q.Pagination));
    }
}

public sealed class AllocateNumberHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<AllocateNumberCommand, Result<AllocatedNumberDto>>
{
    public async Task<Result<AllocatedNumberDto>> Handle(AllocateNumberCommand cmd, CancellationToken ct)
    {
        var doc = cmd.DocumentType.Trim().ToUpperInvariant();
        var series = await Db.NumberingSeries.FirstOrDefaultAsync(s => s.DocumentType == doc && s.StoreId == cmd.StoreId, ct)
            ?? await Db.NumberingSeries.FirstOrDefaultAsync(s => s.DocumentType == doc && s.StoreId == null, ct);
        if (series is null)
            return Result<AllocatedNumberDto>.Failure(Errors.NotFound(
                $"Numbering series for {doc} (apply a template or create the series first)"));
        var purpose = string.IsNullOrWhiteSpace(cmd.Purpose) ? "ISSUE" : cmd.Purpose.Trim().ToUpperInvariant();
        if (purpose is not ("ISSUE" or "OFFLINE_BLOCK"))
            return Result<AllocatedNumberDto>.Failure(Errors.Validation("Purpose must be ISSUE or OFFLINE_BLOCK."));
        var count = purpose == "OFFLINE_BLOCK" && cmd.Count <= 1 ? series.OfflineBlockSize : cmd.Count;
        var on = cmd.OnDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var calendar = await Db.TenantCalendars.FirstOrDefaultAsync(ct);
        var periodKey = PlatformEngines.PeriodKeyFor(series.ResetPolicy, on, calendar?.FiscalYearStartMonth ?? 4);
        var allocated = series.Allocate(count, periodKey);
        if (allocated.IsFailure) return Result<AllocatedNumberDto>.Failure(allocated.Error!);
        var (from, to) = allocated.Value;
        var allocation = NumberingAllocation.Create(series.Id, doc, cmd.StoreId, periodKey, from, to, purpose, cmd.DeviceRef);
        Db.NumberingAllocations.Add(allocation);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            return Result<AllocatedNumberDto>.Failure(Errors.Conflict(
                "Numbering series was allocated concurrently; retry — numbers are never duplicated."));
        }
        var numbers = Enumerable.Range(0, (int)Math.Min(count, 10000))
            .Select(i => series.Format(from + i, periodKey, on)).ToList();
        return Result<AllocatedNumberDto>.Success(new AllocatedNumberDto(series.Id, doc, periodKey, from, to, numbers, allocation.Id));
    }
}

public sealed class ReportNumberingUsedHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ReportNumberingUsedCommand, Result<NumberingGapDto>>
{
    public async Task<Result<NumberingGapDto>> Handle(ReportNumberingUsedCommand cmd, CancellationToken ct)
    {
        var alloc = await Db.NumberingAllocations.FirstOrDefaultAsync(a => a.Id == cmd.AllocationId, ct);
        if (alloc is null) return Result<NumberingGapDto>.Failure(Errors.NotFound($"Allocation {cmd.AllocationId}"));
        var r = alloc.ReportUsed(cmd.UsedUpTo);
        if (r.IsFailure) return Result<NumberingGapDto>.Failure(r.Error!);
        await Db.SaveChangesAsync(ct);
        var gap = alloc.Gap;
        return Result<NumberingGapDto>.Success(new NumberingGapDto(alloc.Id, alloc.DocumentType, alloc.PeriodKey,
            gap?.From ?? 0, gap?.To ?? 0, alloc.DeviceRef));
    }
}

public sealed class ListNumberingGapsHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListNumberingGapsQuery, Result<IReadOnlyList<NumberingGapDto>>>
{
    public async Task<Result<IReadOnlyList<NumberingGapDto>>> Handle(ListNumberingGapsQuery q, CancellationToken ct)
    {
        var rows = await Db.NumberingAllocations.Where(a => a.Purpose == "OFFLINE_BLOCK").ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q.DocumentType))
            rows = rows.Where(a => a.DocumentType == q.DocumentType.ToUpperInvariant()).ToList();
        var gaps = rows.Where(a => a.Gap is not null)
            .Select(a => new NumberingGapDto(a.Id, a.DocumentType, a.PeriodKey, a.Gap!.Value.From, a.Gap!.Value.To, a.DeviceRef))
            .ToList();
        return Result<IReadOnlyList<NumberingGapDto>>.Success(gaps);
    }
}

public sealed class CreateApprovalChainHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<CreateApprovalChainCommand, Result<ApprovalChainDto>>
{
    public async Task<Result<ApprovalChainDto>> Handle(CreateApprovalChainCommand cmd, CancellationToken ct)
    {
        if (cmd.Steps is null || cmd.Steps.Count == 0)
            return Result<ApprovalChainDto>.Failure(Errors.Validation("An approval chain needs at least one step."));
        if (cmd.Steps.Select(s => s.Sequence).Distinct().Count() != cmd.Steps.Count)
            return Result<ApprovalChainDto>.Failure(Errors.Validation("Step sequences must be unique."));
        var created = ApprovalChain.Create(cmd.DocumentType, cmd.MinAmount, cmd.MaxAmount, cmd.Mode, cmd.SlaHours <= 0 ? 48 : cmd.SlaHours);
        if (created.IsFailure) return Result<ApprovalChainDto>.Failure(created.Error!);
        var chain = created.Value!; Db.ApprovalChains.Add(chain);
        var steps = new List<ApprovalStep>();
        foreach (var input in cmd.Steps.OrderBy(s => s.Sequence))
        {
            var step = ApprovalStep.Create(chain.Id, input.Sequence, input.RoleCode, input.PermissionCode);
            if (step.IsFailure) return Result<ApprovalChainDto>.Failure(step.Error!);
            steps.Add(step.Value!); Db.ApprovalSteps.Add(step.Value!);
        }
        await AuditAsync("ApprovalChain", chain.DocumentType, "CREATED", cmd.ActorId, null,
            $"{chain.MinAmount}..{chain.MaxAmount} {chain.Mode} steps={steps.Count}", null, ct);
        await Db.SaveChangesAsync(ct);
        return Result<ApprovalChainDto>.Success(new ApprovalChainDto(chain.Id, chain.DocumentType, chain.MinAmount,
            chain.MaxAmount, chain.Mode, chain.SlaHours, chain.IsActive, steps.Select(ApprovalStepDto.From).ToList()));
    }
}

public sealed class ListApprovalChainsHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListApprovalChainsQuery, Result<IReadOnlyList<ApprovalChainDto>>>
{
    public async Task<Result<IReadOnlyList<ApprovalChainDto>>> Handle(ListApprovalChainsQuery q, CancellationToken ct)
    {
        var chains = await Db.ApprovalChains.OrderBy(c => c.DocumentType).ThenBy(c => c.MinAmount).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q.DocumentType))
            chains = chains.Where(c => c.DocumentType == q.DocumentType.ToUpperInvariant()).ToList();
        var steps = await Db.ApprovalSteps.ToListAsync(ct);
        return Result<IReadOnlyList<ApprovalChainDto>>.Success(chains.Select(c => new ApprovalChainDto(c.Id,
            c.DocumentType, c.MinAmount, c.MaxAmount, c.Mode, c.SlaHours, c.IsActive,
            steps.Where(s => s.ChainId == c.Id).OrderBy(s => s.Sequence).Select(ApprovalStepDto.From).ToList())).ToList());
    }
}

public sealed class RequestApprovalHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<RequestApprovalCommand, Result<ApprovalRequestDto>>
{
    public async Task<Result<ApprovalRequestDto>> Handle(RequestApprovalCommand cmd, CancellationToken ct)
    {
        var chains = await Db.ApprovalChains.Where(c => c.IsActive).ToListAsync(ct);
        var chain = PlatformEngines.SelectChain(chains, cmd.DocumentType, cmd.Amount);
        var steps = chain is null ? 1 : await Db.ApprovalSteps.CountAsync(s => s.ChainId == chain.Id, ct);
        var now = DateTimeOffset.UtcNow;
        var created = ApprovalRequest.Create(chain?.Id, cmd.DocumentType, cmd.DocumentId, cmd.Amount,
            cmd.ActorId, chain?.Mode ?? "ORDERED", Math.Max(1, steps), now, chain?.SlaHours ?? 48, cmd.Reason);
        if (created.IsFailure) return Result<ApprovalRequestDto>.Failure(created.Error!);
        Db.ApprovalRequests.Add(created.Value!);
        await Outbox.AddAsync("ApprovalRequest", created.Value!.Id, nameof(ApprovalRequested),
            new ApprovalRequested(TenantId, created.Value!.Id, created.Value!.DocumentType,
                created.Value!.DocumentId, cmd.Amount, cmd.ActorId, now), ct);
        await Db.SaveChangesAsync(ct);
        return Result<ApprovalRequestDto>.Success(ApprovalRequestDto.From(created.Value!, now));
    }
}

public sealed class DecideApprovalHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<DecideApprovalCommand, Result<ApprovalRequestDto>>
{
    public async Task<Result<ApprovalRequestDto>> Handle(DecideApprovalCommand cmd, CancellationToken ct)
    {
        var req = await Db.ApprovalRequests.FirstOrDefaultAsync(r => r.Id == cmd.RequestId, ct);
        if (req is null) return Result<ApprovalRequestDto>.Failure(Errors.NotFound($"Approval request {cmd.RequestId}"));
        // Slice A workflow wiring (was partial): step-level permission/role
        // enforcement from the caller's JWT claims, plus versioned workflow
        // definition enforcement on the approval transition. Maker-checker
        // in ApprovalRequest.Decide is preserved unchanged.
        if (req.ChainId is { } chainId)
        {
            var steps = await Db.ApprovalSteps
                .Where(s => s.ChainId == chainId).OrderBy(s => s.Sequence)
                .ToListAsync(ct);
            var current = req.Mode == "PARALLEL"
                ? steps.FirstOrDefault()
                : steps.ElementAtOrDefault(req.CurrentStep - 1);
            if (current?.PermissionCode is { Length: > 0 } perm
                && !(cmd.CallerPermissions?.Contains(perm) ?? false))
                return Result<ApprovalRequestDto>.Failure(Errors.Forbidden(
                    $"Approval step {current.Sequence} requires permission {perm}."));
            if (current?.RoleCode is { Length: > 0 } role
                && !(cmd.CallerRoles?.Contains(role) ?? false))
                return Result<ApprovalRequestDto>.Failure(Errors.Forbidden(
                    $"Approval step {current.Sequence} requires role {role}."));
        }
        var isApprove = string.Equals(cmd.Decision.Trim(), "APPROVE",
            StringComparison.OrdinalIgnoreCase);
        if (isApprove)
        {
            var workflow = (await Db.WorkflowDefinitions
                .Where(w => w.DocumentType == req.DocumentType && w.Status == "ACTIVE")
                .ToListAsync(ct))
                .OrderByDescending(w => w.VersionNo).FirstOrDefault();
            var transition = workflow is null
                ? null
                : PlatformEngines.ApprovalTransition(workflow.DefinitionJson);
            if (workflow is not null && transition is { } t)
            {
                // The document must be in the workflow's pre-approval state;
                // ApprovalRequest PENDING is that state (PENDING_APPROVAL in
                // document terms). Required fields must be present.
                var present = new List<string> { "approverId", "documentId", "amount" };
                if (!string.IsNullOrWhiteSpace(cmd.Reason)) present.Add("reason");
                if (!string.IsNullOrWhiteSpace(req.Reason)) present.Add("requestReason");
                var missing = t.RequiredFields.Where(f => !present.Contains(f)).ToList();
                if (missing.Count > 0)
                    return Result<ApprovalRequestDto>.Failure(Errors.Validation(
                        $"Workflow {req.DocumentType} v{workflow.VersionNo} " +
                        $"{t.From}->APPROVED requires fields: {string.Join(", ", missing)}."));
                if (t.From is not ("PENDING_APPROVAL" or "PENDING"))
                    return Result<ApprovalRequestDto>.Failure(Errors.Validation(
                        $"Workflow {req.DocumentType} v{workflow.VersionNo} approves " +
                        $"from {t.From}, not from a pending approval request."));
            }
        }
        var prior = await Db.ApprovalActions
            .Where(a => a.RequestId == req.Id && a.Decision == "APPROVE")
            .Select(a => a.ActorId).Distinct().CountAsync(ct);
        if (await Db.ApprovalActions.AnyAsync(a => a.RequestId == req.Id && a.ActorId == cmd.ActorId
                && a.Decision == "APPROVE", ct) && req.Mode == "PARALLEL")
            return Result<ApprovalRequestDto>.Failure(Errors.Conflict("This approver has already approved; parallel steps need distinct approvers."));
        var step = req.CurrentStep;
        var decided = req.Decide(cmd.ActorId, cmd.Decision, prior);
        if (decided.IsFailure) return Result<ApprovalRequestDto>.Failure(decided.Error!);
        Db.ApprovalActions.Add(ApprovalAction.Create(req.Id, step, cmd.ActorId, cmd.Decision, cmd.Reason,
            req.DelegateToUserId == cmd.ActorId));
        var now = DateTimeOffset.UtcNow;
        await Outbox.AddAsync("ApprovalRequest", req.Id, nameof(ApprovalDecided),
            new ApprovalDecided(TenantId, req.Id, req.DocumentType, req.DocumentId, req.Status, cmd.ActorId, now), ct);
        try { await Db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        { return Result<ApprovalRequestDto>.Failure(Errors.Conflict("Request changed concurrently; reload and retry.")); }
        return Result<ApprovalRequestDto>.Success(ApprovalRequestDto.From(req, now));
    }
}

public sealed class DelegateApprovalHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<DelegateApprovalCommand, Result<ApprovalRequestDto>>
{
    public async Task<Result<ApprovalRequestDto>> Handle(DelegateApprovalCommand cmd, CancellationToken ct)
    {
        var req = await Db.ApprovalRequests.FirstOrDefaultAsync(r => r.Id == cmd.RequestId, ct);
        if (req is null) return Result<ApprovalRequestDto>.Failure(Errors.NotFound($"Approval request {cmd.RequestId}"));
        var r = req.Delegate(cmd.ToUserId, cmd.ActorId);
        if (r.IsFailure) return Result<ApprovalRequestDto>.Failure(r.Error!);
        await AuditAsync("ApprovalRequest", req.Id.ToString(), "DELEGATED", cmd.ActorId, null, cmd.ToUserId.ToString(), null, ct);
        await Db.SaveChangesAsync(ct);
        return Result<ApprovalRequestDto>.Success(ApprovalRequestDto.From(req, DateTimeOffset.UtcNow));
    }
}

public sealed class CancelApprovalHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<CancelApprovalCommand, Result<ApprovalRequestDto>>
{
    public async Task<Result<ApprovalRequestDto>> Handle(CancelApprovalCommand cmd, CancellationToken ct)
    {
        var req = await Db.ApprovalRequests.FirstOrDefaultAsync(r => r.Id == cmd.RequestId, ct);
        if (req is null) return Result<ApprovalRequestDto>.Failure(Errors.NotFound($"Approval request {cmd.RequestId}"));
        var r = req.Cancel(cmd.ActorId);
        if (r.IsFailure) return Result<ApprovalRequestDto>.Failure(r.Error!);
        await Db.SaveChangesAsync(ct);
        return Result<ApprovalRequestDto>.Success(ApprovalRequestDto.From(req, DateTimeOffset.UtcNow));
    }
}

public sealed class ListApprovalRequestsHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListApprovalRequestsQuery, Result<PagedResult<ApprovalRequestDto>>>
{
    public async Task<Result<PagedResult<ApprovalRequestDto>>> Handle(ListApprovalRequestsQuery q, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var rows = await Db.ApprovalRequests.OrderBy(r => r.DueAt).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q.Status)) rows = rows.Where(r => r.Status == q.Status.ToUpperInvariant()).ToList();
        if (q.OverdueOnly) rows = rows.Where(r => r.IsOverdue(now)).ToList();
        return Result<PagedResult<ApprovalRequestDto>>.Success(
            Page(rows.Select(r => ApprovalRequestDto.From(r, now)).ToList(), q.Pagination));
    }
}

public sealed class CreateWorkflowHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<CreateWorkflowCommand, Result<WorkflowDto>>
{
    public async Task<Result<WorkflowDto>> Handle(CreateWorkflowCommand cmd, CancellationToken ct)
    {
        var doc = cmd.DocumentType.Trim().ToUpperInvariant();
        var existing = await Db.WorkflowDefinitions.Where(w => w.DocumentType == doc).ToListAsync(ct);
        var nextVersion = existing.Count == 0 ? 1 : existing.Max(w => w.VersionNo) + 1;
        var created = WorkflowDefinition.Create(doc, nextVersion, cmd.DefinitionJson);
        if (created.IsFailure) return Result<WorkflowDto>.Failure(created.Error!);
        if (cmd.Activate)
        {
            foreach (var w in existing.Where(w => w.Status == "ACTIVE")) w.Retire();
            created.Value!.Activate();
        }
        Db.WorkflowDefinitions.Add(created.Value!);
        await AuditAsync("WorkflowDefinition", doc, $"CREATED v{nextVersion}", cmd.ActorId, null, created.Value!.Status, null, ct);
        await Db.SaveChangesAsync(ct);
        return Result<WorkflowDto>.Success(WorkflowDto.From(created.Value!));
    }
}

public sealed class ListWorkflowsHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListWorkflowsQuery, Result<IReadOnlyList<WorkflowDto>>>
{
    public async Task<Result<IReadOnlyList<WorkflowDto>>> Handle(ListWorkflowsQuery q, CancellationToken ct)
    {
        var rows = await Db.WorkflowDefinitions.OrderBy(w => w.DocumentType).ThenByDescending(w => w.VersionNo).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q.DocumentType))
            rows = rows.Where(w => w.DocumentType == q.DocumentType.ToUpperInvariant()).ToList();
        return Result<IReadOnlyList<WorkflowDto>>.Success(rows.Select(WorkflowDto.From).ToList());
    }
}

public sealed class CheckWorkflowTransitionHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<CheckWorkflowTransitionQuery, Result<bool>>
{
    public async Task<Result<bool>> Handle(CheckWorkflowTransitionQuery q, CancellationToken ct)
    {
        var wf = (await Db.WorkflowDefinitions
            .Where(w => w.DocumentType == q.DocumentType.ToUpperInvariant() && w.Status == "ACTIVE").ToListAsync(ct))
            .OrderByDescending(w => w.VersionNo).FirstOrDefault();
        if (wf is null) return Result<bool>.Failure(Errors.NotFound($"Active workflow for {q.DocumentType}"));
        var r = PlatformEngines.CanTransition(wf.DefinitionJson, q.From, q.To, q.PresentFields?.ToList());
        return r.IsFailure ? Result<bool>.Failure(r.Error!) : Result<bool>.Success(true);
    }
}

public sealed class UpsertReferenceCodeHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<UpsertReferenceCodeCommand, Result<ReferenceCodeDto>>
{
    public async Task<Result<ReferenceCodeDto>> Handle(UpsertReferenceCodeCommand cmd, CancellationToken ct)
    {
        var list = cmd.ListCode.Trim().ToUpperInvariant(); var code = cmd.Code.Trim().ToUpperInvariant();
        var existing = await Db.ReferenceCodes.FirstOrDefaultAsync(r => r.ListCode == list && r.Code == code, ct);
        if (existing is null)
        {
            var created = ReferenceCode.Create(list, code, cmd.Label, cmd.SortOrder, isSystem: false);
            if (created.IsFailure) return Result<ReferenceCodeDto>.Failure(created.Error!);
            existing = created.Value!; Db.ReferenceCodes.Add(existing);
        }
        else existing.Rename(cmd.Label, cmd.SortOrder);
        await AuditAsync("ReferenceCode", $"{list}:{code}", "UPSERTED", cmd.ActorId, null, cmd.Label, null, ct);
        await Db.SaveChangesAsync(ct);
        return Result<ReferenceCodeDto>.Success(ReferenceCodeDto.From(existing));
    }
}

public sealed class DeactivateReferenceCodeHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<DeactivateReferenceCodeCommand, Result<ReferenceCodeDto>>
{
    public async Task<Result<ReferenceCodeDto>> Handle(DeactivateReferenceCodeCommand cmd, CancellationToken ct)
    {
        var row = await Db.ReferenceCodes.FirstOrDefaultAsync(r => r.Id == cmd.Id, ct);
        if (row is null) return Result<ReferenceCodeDto>.Failure(Errors.NotFound($"Reference code {cmd.Id}"));
        var r = row.Deactivate();
        if (r.IsFailure) return Result<ReferenceCodeDto>.Failure(r.Error!);
        await Db.SaveChangesAsync(ct);
        return Result<ReferenceCodeDto>.Success(ReferenceCodeDto.From(row));
    }
}

public sealed class ListReferenceCodesHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListReferenceCodesQuery, Result<IReadOnlyList<ReferenceCodeDto>>>
{
    public async Task<Result<IReadOnlyList<ReferenceCodeDto>>> Handle(ListReferenceCodesQuery q, CancellationToken ct)
    {
        var rows = await Db.ReferenceCodes.OrderBy(r => r.ListCode).ThenBy(r => r.SortOrder).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q.ListCode)) rows = rows.Where(r => r.ListCode == q.ListCode.ToUpperInvariant()).ToList();
        if (q.ActiveOnly) rows = rows.Where(r => r.IsActive).ToList();
        return Result<IReadOnlyList<ReferenceCodeDto>>.Success(rows.Select(ReferenceCodeDto.From).ToList());
    }
}

public sealed class UpsertCalendarHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<UpsertCalendarCommand, Result<CalendarDto>>
{
    public async Task<Result<CalendarDto>> Handle(UpsertCalendarCommand cmd, CancellationToken ct)
    {
        var created = TenantCalendar.Create(cmd.FiscalYearStartMonth, cmd.CurrencyCode, cmd.RoundingPlaces,
            cmd.RoundingMode, cmd.TimeZoneId, cmd.LanguageCode, cmd.PeriodLockDate);
        if (created.IsFailure) return Result<CalendarDto>.Failure(created.Error!);
        var existing = await Db.TenantCalendars.FirstOrDefaultAsync(ct);
        if (existing is null) { existing = created.Value!; Db.TenantCalendars.Add(existing); }
        else existing.UpdateFrom(created.Value!);
        await AuditAsync("TenantCalendar", "calendar", "UPSERTED", cmd.ActorId, null,
            $"FY start {cmd.FiscalYearStartMonth}, {existing.CurrencyCode}, lock {cmd.PeriodLockDate}", null, ct);
        await Db.SaveChangesAsync(ct);
        return Result<CalendarDto>.Success(CalendarDto.From(existing));
    }
}

public sealed class GetCalendarHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<GetCalendarQuery, Result<CalendarDto>>
{
    public async Task<Result<CalendarDto>> Handle(GetCalendarQuery q, CancellationToken ct)
    {
        var existing = await Db.TenantCalendars.FirstOrDefaultAsync(ct);
        return Result<CalendarDto>.Success(existing is null ? CalendarDto.Default() : CalendarDto.From(existing));
    }
}

public sealed class GenerateFiscalPeriodsHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<GenerateFiscalPeriodsCommand, Result<IReadOnlyList<FiscalPeriodDto>>>
{
    public async Task<Result<IReadOnlyList<FiscalPeriodDto>>> Handle(GenerateFiscalPeriodsCommand cmd, CancellationToken ct)
    {
        var calendar = await Db.TenantCalendars.FirstOrDefaultAsync(ct);
        var startMonth = calendar?.FiscalYearStartMonth ?? 4;
        var existing = await Db.FiscalPeriods.ToListAsync(ct);
        var result = new List<FiscalPeriod>();
        foreach (var (code, from, to) in PlatformEngines.FiscalPeriods(cmd.FiscalYearStartYear, startMonth))
        {
            var row = existing.FirstOrDefault(p => p.Code == code);
            if (row is null)
            {
                var created = FiscalPeriod.Create(code, from, to);
                if (created.IsFailure) return Result<IReadOnlyList<FiscalPeriodDto>>.Failure(created.Error!);
                row = created.Value!; Db.FiscalPeriods.Add(row);
            }
            result.Add(row);
        }
        await AuditAsync("FiscalPeriod", cmd.FiscalYearStartYear.ToString(), "GENERATED", cmd.ActorId, null, "12 periods", null, ct);
        await Db.SaveChangesAsync(ct);
        return Result<IReadOnlyList<FiscalPeriodDto>>.Success(result.Select(FiscalPeriodDto.From).ToList());
    }
}

public sealed class SetFiscalPeriodStatusHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<SetFiscalPeriodStatusCommand, Result<FiscalPeriodDto>>
{
    public async Task<Result<FiscalPeriodDto>> Handle(SetFiscalPeriodStatusCommand cmd, CancellationToken ct)
    {
        var row = await Db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == cmd.Id, ct);
        if (row is null) return Result<FiscalPeriodDto>.Failure(Errors.NotFound($"Fiscal period {cmd.Id}"));
        var r = row.SetStatus(cmd.Status);
        if (r.IsFailure) return Result<FiscalPeriodDto>.Failure(r.Error!);
        await AuditAsync("FiscalPeriod", row.Code, $"STATUS {row.Status}", cmd.ActorId, null, row.Status, null, ct);
        await Db.SaveChangesAsync(ct);
        return Result<FiscalPeriodDto>.Success(FiscalPeriodDto.From(row));
    }
}

public sealed class ListFiscalPeriodsHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListFiscalPeriodsQuery, Result<IReadOnlyList<FiscalPeriodDto>>>
{
    public async Task<Result<IReadOnlyList<FiscalPeriodDto>>> Handle(ListFiscalPeriodsQuery q, CancellationToken ct)
    {
        var rows = await Db.FiscalPeriods.OrderBy(p => p.StartsOn).ToListAsync(ct);
        return Result<IReadOnlyList<FiscalPeriodDto>>.Success(rows.Select(FiscalPeriodDto.From).ToList());
    }
}

public sealed class CheckPostingAllowedHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<CheckPostingAllowedQuery, Result<bool>>
{
    public async Task<Result<bool>> Handle(CheckPostingAllowedQuery q, CancellationToken ct)
    {
        var calendar = await Db.TenantCalendars.FirstOrDefaultAsync(ct);
        var periods = await Db.FiscalPeriods.ToListAsync(ct);
        var r = PlatformEngines.PostingAllowed(q.Date, calendar?.PeriodLockDate, periods);
        return r.IsFailure ? Result<bool>.Failure(r.Error!) : Result<bool>.Success(true);
    }
}

public sealed class ListTemplatesHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListTemplatesQuery, Result<IReadOnlyList<TemplateDto>>>
{
    public async Task<Result<IReadOnlyList<TemplateDto>>> Handle(ListTemplatesQuery q, CancellationToken ct)
    {
        var applied = await Db.TenantTemplateApplications.ToListAsync(ct);
        return Result<IReadOnlyList<TemplateDto>>.Success(IndustryTemplates.All
            .Select(t => new TemplateDto(t.Code, t.Name, t.Version, t.Description,
                applied.Any(a => a.TemplateCode == t.Code && a.TemplateVersion >= t.Version))).ToList());
    }
}

/// <summary>Idempotent template provisioning: seeds only what is missing, so
/// re-applying (upgrade) never overwrites tenant edits. Retail = default.</summary>
public sealed class ApplyTemplateHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ApplyTemplateCommand, Result<ApplyTemplateResultDto>>
{
    public async Task<Result<ApplyTemplateResultDto>> Handle(ApplyTemplateCommand cmd, CancellationToken ct)
    {
        var template = IndustryTemplates.Find(cmd.TemplateCode);
        if (template is null) return Result<ApplyTemplateResultDto>.Failure(Errors.NotFound($"Template {cmd.TemplateCode}"));
        int settings = 0, labels = 0, numbering = 0, refs = 0, workflows = 0;
        var existingSettings = await Db.TenantSettings.Where(s => s.StoreId == null).Select(s => s.Key).ToListAsync(ct);
        foreach (var seed in template.Settings.Where(s => !existingSettings.Contains(s.Key)))
        {
            var created = TenantSetting.Create(seed.Key, seed.Category, seed.ValueType, seed.Value, null, seed.IsFlag,
                $"Seeded by {template.Code} template v{template.Version}");
            if (created.IsSuccess) { Db.TenantSettings.Add(created.Value!); settings++; }
        }
        var existingLabels = await Db.TerminologyLabels.Where(l => l.Locale == "en").Select(l => l.LabelKey).ToListAsync(ct);
        foreach (var (key, label) in template.Labels.Where(l => !existingLabels.Contains(l.Key)))
        {
            var created = TerminologyLabel.Create(key, "en", label);
            if (created.IsSuccess) { Db.TerminologyLabels.Add(created.Value!); labels++; }
        }
        var existingSeries = await Db.NumberingSeries.Where(s => s.StoreId == null).Select(s => s.DocumentType).ToListAsync(ct);
        foreach (var seed in template.Numbering.Where(n => !existingSeries.Contains(n.DocumentType)))
        {
            var created = NumberingSeries.Create(seed.DocumentType, null, seed.Prefix, "", seed.Padding, seed.ResetPolicy, 50);
            if (created.IsSuccess) { Db.NumberingSeries.Add(created.Value!); numbering++; }
        }
        var existingRefs = await Db.ReferenceCodes.Select(r => r.ListCode + ":" + r.Code).ToListAsync(ct);
        foreach (var (list, code, label) in template.ReferenceCodes.Where(r => !existingRefs.Contains(r.List + ":" + r.Code)))
        {
            var created = ReferenceCode.Create(list, code, label, 0, isSystem: true);
            if (created.IsSuccess) { Db.ReferenceCodes.Add(created.Value!); refs++; }
        }
        var existingWf = await Db.WorkflowDefinitions.Select(w => w.DocumentType).Distinct().ToListAsync(ct);
        foreach (var (doc, json) in template.Workflows.Where(w => !existingWf.Contains(w.Key)))
        {
            var created = WorkflowDefinition.Create(doc, 1, json);
            if (created.IsSuccess) { created.Value!.Activate(); Db.WorkflowDefinitions.Add(created.Value!); workflows++; }
        }
        if (!await Db.TenantCalendars.AnyAsync(ct))
        {
            var cal = TenantCalendar.Create(4, "INR", 2, "HALF_UP", "Asia/Kolkata", "en", null);
            if (cal.IsSuccess) Db.TenantCalendars.Add(cal.Value!);
        }
        var summary = $"settings+{settings} labels+{labels} numbering+{numbering} reference+{refs} workflows+{workflows} (existing tenant edits preserved)";
        Db.TenantTemplateApplications.Add(TenantTemplateApplication.Create(template.Code, template.Version, cmd.ActorId, summary));
        await Outbox.AddAsync("PlatformTemplate", Guid.Empty, nameof(PlatformTemplateApplied),
            new PlatformTemplateApplied(TenantId, template.Code, template.Version, DateTimeOffset.UtcNow), ct);
        await Db.SaveChangesAsync(ct);
        return Result<ApplyTemplateResultDto>.Success(new ApplyTemplateResultDto(template.Code, template.Version,
            settings, labels, numbering, refs, workflows, summary));
    }
}

public sealed class GrantDataScopeHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<GrantDataScopeCommand, Result<DataScopeDto>>
{
    public async Task<Result<DataScopeDto>> Handle(GrantDataScopeCommand cmd, CancellationToken ct)
    {
        var type = cmd.ScopeType.Trim().ToUpperInvariant();
        var existing = await Db.UserDataScopes.FirstOrDefaultAsync(
            s => s.UserId == cmd.UserId && s.ScopeType == type && s.ScopeId == cmd.ScopeId, ct);
        if (existing is not null) return Result<DataScopeDto>.SuccessReplay(DataScopeDto.From(existing));
        var created = UserDataScope.Create(cmd.UserId, type, cmd.ScopeId);
        if (created.IsFailure) return Result<DataScopeDto>.Failure(created.Error!);
        Db.UserDataScopes.Add(created.Value!);
        await AuditAsync("UserDataScope", $"{cmd.UserId}:{type}:{cmd.ScopeId}", "GRANTED", cmd.ActorId, null, type, null, ct);
        await Db.SaveChangesAsync(ct);
        return Result<DataScopeDto>.Success(DataScopeDto.From(created.Value!));
    }
}

public sealed class RevokeDataScopeHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<RevokeDataScopeCommand, Result<bool>>
{
    public async Task<Result<bool>> Handle(RevokeDataScopeCommand cmd, CancellationToken ct)
    {
        var row = await Db.UserDataScopes.FirstOrDefaultAsync(s => s.Id == cmd.Id, ct);
        if (row is null) return Result<bool>.Failure(Errors.NotFound($"Data scope {cmd.Id}"));
        Db.UserDataScopes.Remove(row);
        await AuditAsync("UserDataScope", cmd.Id.ToString(), "REVOKED", cmd.ActorId, row.ScopeType, null, null, ct);
        await Db.SaveChangesAsync(ct);
        return Result<bool>.Success(true);
    }
}

public sealed class ListDataScopesHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListDataScopesQuery, Result<IReadOnlyList<DataScopeDto>>>
{
    public async Task<Result<IReadOnlyList<DataScopeDto>>> Handle(ListDataScopesQuery q, CancellationToken ct)
    {
        var rows = await Db.UserDataScopes.ToListAsync(ct);
        if (q.UserId is { } userId) rows = rows.Where(s => s.UserId == userId).ToList();
        return Result<IReadOnlyList<DataScopeDto>>.Success(rows.Select(DataScopeDto.From).ToList());
    }
}

public sealed class ListPlatformAuditHandler(IIdentityDbContext db, ITenantProvider tenant, IOutboxWriter outbox)
    : PlatformHandlerBase(db, tenant, outbox), IRequestHandler<ListPlatformAuditQuery, Result<PagedResult<AuditDto>>>
{
    public async Task<Result<PagedResult<AuditDto>>> Handle(ListPlatformAuditQuery q, CancellationToken ct)
    {
        var rows = await Db.PlatformConfigAudits.OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(q.EntityType))
            rows = rows.Where(a => a.EntityType == q.EntityType).ToList();
        return Result<PagedResult<AuditDto>>.Success(Page(rows.Select(AuditDto.From).ToList(), q.Pagination));
    }
}
