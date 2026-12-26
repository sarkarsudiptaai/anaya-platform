using System.Text.Json;
using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>
/// Slice 11 domain-agnostic platform (E9). Identity (5001) owns platform
/// configuration: tenant settings/feature flags (S-E9.3), numbering
/// (S-E9.4), approval chains (S-E9.5), workflows (S-E9.2), reference data
/// (S-E9.14), tenant calendar (S-E9.13), industry templates (S-E9.10),
/// terminology labels and data scopes (S-E9.12). Adopted, reversible:
/// retail is the default seed configuration; templates are data only —
/// applying one seeds settings/labels/numbering/reference codes/workflows,
/// it claims no vertical functionality beyond that configuration.
/// </summary>
public abstract class PlatformEntity : IAuditable
{
    public Guid Id { get; protected set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    protected static string Req(string? v) => (v ?? string.Empty).Trim();
    protected static string? Opt(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

/// <summary>Typed tenant setting or feature flag; store row overrides tenant row.</summary>
public sealed class TenantSetting : PlatformEntity
{
    public string Key { get; private set; } = "";
    public string Category { get; private set; } = "GENERAL";
    public string ValueType { get; private set; } = "STRING"; // BOOL|INT|DECIMAL|STRING|JSON
    public string Value { get; private set; } = "";
    public Guid? StoreId { get; private set; }
    public bool IsFeatureFlag { get; private set; }
    public string? Description { get; private set; }
    private TenantSetting() { }
    public static Result<TenantSetting> Create(string key, string? category, string valueType,
        string value, Guid? storeId, bool isFeatureFlag, string? description)
    {
        var check = PlatformEngines.ValidateSettingValue(valueType, value);
        if (string.IsNullOrWhiteSpace(key)) return Result<TenantSetting>.Failure(Errors.Validation("Setting key is required."));
        if (check.IsFailure) return Result<TenantSetting>.Failure(check.Error!);
        return Result<TenantSetting>.Success(new TenantSetting
        {
            Key = Req(key).ToLowerInvariant(), Category = string.IsNullOrWhiteSpace(category) ? "GENERAL" : Req(category).ToUpperInvariant(),
            ValueType = Req(valueType).ToUpperInvariant(), Value = value.Trim(), StoreId = storeId,
            IsFeatureFlag = isFeatureFlag, Description = Opt(description),
        });
    }
    public Result Update(string value, string? description)
    {
        var check = PlatformEngines.ValidateSettingValue(ValueType, value);
        if (check.IsFailure) return check;
        Value = value.Trim(); if (description is not null) Description = Opt(description);
        return Result.Success();
    }
    public bool BoolValue => ValueType == "BOOL" && bool.TryParse(Value, out var b) && b;
}

/// <summary>Terminology/label override per locale (domain-agnostic UX).</summary>
public sealed class TerminologyLabel : PlatformEntity
{
    public string LabelKey { get; private set; } = "";
    public string Locale { get; private set; } = "en";
    public string Label { get; private set; } = "";
    private TerminologyLabel() { }
    public static Result<TerminologyLabel> Create(string key, string? locale, string label)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(label))
            return Result<TerminologyLabel>.Failure(Errors.Validation("LabelKey and Label are required."));
        return Result<TerminologyLabel>.Success(new TerminologyLabel
        { LabelKey = Req(key).ToLowerInvariant(), Locale = string.IsNullOrWhiteSpace(locale) ? "en" : Req(locale), Label = Req(label) });
    }
    public void Rename(string label) => Label = Req(label);
}

/// <summary>Document numbering series per tenant/store/document (S-E9.4).</summary>
public sealed class NumberingSeries : PlatformEntity
{
    public string DocumentType { get; private set; } = "";
    public Guid? StoreId { get; private set; }
    public string Prefix { get; private set; } = "";
    public string Suffix { get; private set; } = "";
    public int Padding { get; private set; } = 6;
    public string ResetPolicy { get; private set; } = "FISCAL_YEAR"; // NEVER|FISCAL_YEAR|MONTHLY
    public string? PeriodKey { get; private set; }
    public long NextNumber { get; private set; } = 1;
    public int OfflineBlockSize { get; private set; } = 50;
    public bool IsActive { get; private set; } = true;
    private NumberingSeries() { }
    public static Result<NumberingSeries> Create(string documentType, Guid? storeId, string? prefix,
        string? suffix, int padding, string? resetPolicy, int offlineBlockSize, long startAt = 1)
    {
        if (string.IsNullOrWhiteSpace(documentType)) return Result<NumberingSeries>.Failure(Errors.Validation("DocumentType is required."));
        if (padding is < 1 or > 12) return Result<NumberingSeries>.Failure(Errors.Validation("Padding must be 1..12."));
        var reset = string.IsNullOrWhiteSpace(resetPolicy) ? "FISCAL_YEAR" : Req(resetPolicy).ToUpperInvariant();
        if (reset is not ("NEVER" or "FISCAL_YEAR" or "MONTHLY")) return Result<NumberingSeries>.Failure(Errors.Validation("ResetPolicy must be NEVER, FISCAL_YEAR or MONTHLY."));
        if (offlineBlockSize is < 1 or > 10000) return Result<NumberingSeries>.Failure(Errors.Validation("OfflineBlockSize must be 1..10000."));
        if (startAt < 1) return Result<NumberingSeries>.Failure(Errors.Validation("StartAt must be >= 1."));
        return Result<NumberingSeries>.Success(new NumberingSeries
        {
            DocumentType = Req(documentType).ToUpperInvariant(), StoreId = storeId, Prefix = prefix ?? "",
            Suffix = suffix ?? "", Padding = padding, ResetPolicy = reset,
            OfflineBlockSize = offlineBlockSize, NextNumber = startAt,
        });
    }
    /// <summary>Atomically (within the caller's transaction + Version concurrency
    /// token) reserve <paramref name="count"/> numbers for a period. A period
    /// change under FISCAL_YEAR/MONTHLY resets the counter — old-period numbers
    /// are never reissued because the period key is part of the identity.</summary>
    public Result<(long From, long To)> Allocate(int count, string periodKey)
    {
        if (!IsActive) return Result<(long, long)>.Failure(Errors.Validation("Numbering series is inactive."));
        if (count < 1) return Result<(long, long)>.Failure(Errors.Validation("Count must be >= 1."));
        if (ResetPolicy != "NEVER" && PeriodKey is not null && PeriodKey != periodKey) NextNumber = 1;
        PeriodKey = periodKey;
        var from = NextNumber; NextNumber += count;
        return Result<(long, long)>.Success((from, from + count - 1));
    }
    public string Format(long number, string periodKey, DateOnly on) =>
        PlatformEngines.FormatNumber(Prefix, Suffix, Padding, number, periodKey, on);
    public void Deactivate() => IsActive = false;
}

/// <summary>One allocation (single issue or offline block) for gap audit.</summary>
public sealed class NumberingAllocation : PlatformEntity
{
    public Guid SeriesId { get; private set; }
    public string DocumentType { get; private set; } = "";
    public Guid? StoreId { get; private set; }
    public string PeriodKey { get; private set; } = "";
    public long FromNumber { get; private set; }
    public long ToNumber { get; private set; }
    public long? UsedUpTo { get; private set; }
    public string Purpose { get; private set; } = "ISSUE"; // ISSUE|OFFLINE_BLOCK
    public string? DeviceRef { get; private set; }
    private NumberingAllocation() { }
    public static NumberingAllocation Create(Guid seriesId, string documentType, Guid? storeId,
        string periodKey, long from, long to, string purpose, string? deviceRef) => new()
        {
            SeriesId = seriesId, DocumentType = documentType, StoreId = storeId, PeriodKey = periodKey,
            FromNumber = from, ToNumber = to, Purpose = purpose, DeviceRef = Opt(deviceRef),
            UsedUpTo = purpose == "ISSUE" ? to : null,
        };
    public Result ReportUsed(long usedUpTo)
    {
        if (usedUpTo < FromNumber - 1 || usedUpTo > ToNumber)
            return Result.Failure(Errors.Validation($"UsedUpTo must be within {FromNumber - 1}..{ToNumber}."));
        UsedUpTo = usedUpTo; return Result.Success();
    }
    /// <summary>Unreported tail of an offline block = reportable gap.</summary>
    public (long From, long To)? Gap => UsedUpTo is null
        ? (FromNumber, ToNumber)
        : UsedUpTo.Value < ToNumber ? (UsedUpTo.Value + 1, ToNumber) : null;
}

/// <summary>Approval chain for a document type + amount band (S-E9.5).</summary>
public sealed class ApprovalChain : PlatformEntity
{
    public string DocumentType { get; private set; } = "";
    public decimal MinAmount { get; private set; }
    public decimal? MaxAmount { get; private set; }
    public string Mode { get; private set; } = "ORDERED"; // ORDERED|PARALLEL
    public int SlaHours { get; private set; } = 48;
    public bool IsActive { get; private set; } = true;
    private ApprovalChain() { }
    public static Result<ApprovalChain> Create(string documentType, decimal minAmount, decimal? maxAmount, string? mode, int slaHours)
    {
        if (string.IsNullOrWhiteSpace(documentType)) return Result<ApprovalChain>.Failure(Errors.Validation("DocumentType is required."));
        if (minAmount < 0 || (maxAmount is not null && maxAmount < minAmount))
            return Result<ApprovalChain>.Failure(Errors.Validation("Amount band is invalid (0 <= min <= max)."));
        var m = string.IsNullOrWhiteSpace(mode) ? "ORDERED" : Req(mode).ToUpperInvariant();
        if (m is not ("ORDERED" or "PARALLEL")) return Result<ApprovalChain>.Failure(Errors.Validation("Mode must be ORDERED or PARALLEL."));
        if (slaHours is < 1 or > 720) return Result<ApprovalChain>.Failure(Errors.Validation("SlaHours must be 1..720."));
        return Result<ApprovalChain>.Success(new ApprovalChain
        { DocumentType = Req(documentType).ToUpperInvariant(), MinAmount = minAmount, MaxAmount = maxAmount, Mode = m, SlaHours = slaHours });
    }
    public bool Covers(decimal amount) => IsActive && amount >= MinAmount && (MaxAmount is null || amount <= MaxAmount);
    public void Deactivate() => IsActive = false;
}

public sealed class ApprovalStep : PlatformEntity
{
    public Guid ChainId { get; private set; }
    public int Sequence { get; private set; }
    public string? RoleCode { get; private set; }
    public string? PermissionCode { get; private set; }
    private ApprovalStep() { }
    public static Result<ApprovalStep> Create(Guid chainId, int sequence, string? roleCode, string? permissionCode)
    {
        if (chainId == Guid.Empty || sequence < 1) return Result<ApprovalStep>.Failure(Errors.Validation("ChainId and Sequence >= 1 are required."));
        if (string.IsNullOrWhiteSpace(roleCode) && string.IsNullOrWhiteSpace(permissionCode))
            return Result<ApprovalStep>.Failure(Errors.Validation("A step needs a RoleCode or a PermissionCode."));
        return Result<ApprovalStep>.Success(new ApprovalStep
        { ChainId = chainId, Sequence = sequence, RoleCode = Opt(roleCode)?.ToUpperInvariant(), PermissionCode = Opt(permissionCode) });
    }
}

/// <summary>One approval request routed through a chain. Maker-checker is a
/// domain guard: the requester can never approve their own document.</summary>
public sealed class ApprovalRequest : PlatformEntity
{
    public Guid? ChainId { get; private set; }
    public string DocumentType { get; private set; } = "";
    public string DocumentId { get; private set; } = "";
    public decimal Amount { get; private set; }
    public Guid RequestedBy { get; private set; }
    public string Status { get; private set; } = "PENDING"; // PENDING|APPROVED|REJECTED|CANCELLED
    public string Mode { get; private set; } = "ORDERED";
    public int CurrentStep { get; private set; } = 1;
    public int TotalSteps { get; private set; } = 1;
    public DateTimeOffset DueAt { get; private set; }
    public Guid? DelegateToUserId { get; private set; }
    public string? Reason { get; private set; }
    private ApprovalRequest() { }
    public static Result<ApprovalRequest> Create(Guid? chainId, string documentType, string documentId,
        decimal amount, Guid requestedBy, string mode, int totalSteps, DateTimeOffset now, int slaHours, string? reason)
    {
        if (string.IsNullOrWhiteSpace(documentType) || string.IsNullOrWhiteSpace(documentId))
            return Result<ApprovalRequest>.Failure(Errors.Validation("DocumentType and DocumentId are required."));
        if (requestedBy == Guid.Empty) return Result<ApprovalRequest>.Failure(Errors.Validation("RequestedBy (JWT actor) is required."));
        if (amount < 0) return Result<ApprovalRequest>.Failure(Errors.Validation("Amount cannot be negative."));
        return Result<ApprovalRequest>.Success(new ApprovalRequest
        {
            ChainId = chainId, DocumentType = Req(documentType).ToUpperInvariant(), DocumentId = Req(documentId),
            Amount = amount, RequestedBy = requestedBy, Mode = mode, TotalSteps = Math.Max(1, totalSteps),
            DueAt = now.AddHours(Math.Max(1, slaHours)), Reason = Opt(reason),
            // No chain covers the amount: auto-approved is NEVER assumed — a
            // single-step manager approval is required (fail-closed default).
            Status = "PENDING",
        });
    }
    public bool IsOverdue(DateTimeOffset now) => Status == "PENDING" && now > DueAt;
    public Result Delegate(Guid toUserId, Guid actor)
    {
        if (Status != "PENDING") return Result.Failure(Errors.Validation("Only a pending request can be delegated."));
        if (toUserId == Guid.Empty || toUserId == RequestedBy)
            return Result.Failure(Errors.Validation("Delegate cannot be empty or the requester (maker-checker)."));
        DelegateToUserId = toUserId; return Result.Success();
    }
    /// <summary>Record one decision. <paramref name="priorApprovals"/> = distinct
    /// approvers already recorded (parallel mode). Returns the new status.</summary>
    public Result<string> Decide(Guid actor, string decision, int priorApprovals)
    {
        if (Status != "PENDING") return Result<string>.Failure(Errors.Conflict($"Request is {Status}, not PENDING."));
        if (actor == Guid.Empty) return Result<string>.Failure(Errors.Validation("Actor (JWT) is required."));
        if (actor == RequestedBy) return Result<string>.Failure(Errors.Forbidden("Maker-checker: the requester cannot approve their own document."));
        var d = Req(decision).ToUpperInvariant();
        if (d is not ("APPROVE" or "REJECT")) return Result<string>.Failure(Errors.Validation("Decision must be APPROVE or REJECT."));
        if (d == "REJECT") { Status = "REJECTED"; return Result<string>.Success(Status); }
        if (Mode == "PARALLEL")
        {
            if (priorApprovals + 1 >= TotalSteps) Status = "APPROVED";
        }
        else if (CurrentStep >= TotalSteps) Status = "APPROVED";
        else CurrentStep++;
        return Result<string>.Success(Status);
    }
    public Result Cancel(Guid actor)
    {
        if (Status != "PENDING") return Result.Failure(Errors.Conflict($"Request is {Status}, not PENDING."));
        if (actor != RequestedBy) return Result.Failure(Errors.Forbidden("Only the requester can cancel their request."));
        Status = "CANCELLED"; return Result.Success();
    }
}

public sealed class ApprovalAction : PlatformEntity
{
    public Guid RequestId { get; private set; }
    public int StepSequence { get; private set; }
    public Guid ActorId { get; private set; }
    public string Decision { get; private set; } = "";
    public string? Reason { get; private set; }
    public bool WasDelegated { get; private set; }
    private ApprovalAction() { }
    public static ApprovalAction Create(Guid requestId, int step, Guid actor, string decision, string? reason, bool wasDelegated) => new()
    { RequestId = requestId, StepSequence = step, ActorId = actor, Decision = Req(decision).ToUpperInvariant(), Reason = Opt(reason), WasDelegated = wasDelegated };
}

/// <summary>Versioned workflow/state-machine definition as data (S-E9.2).
/// Definition JSON: {states:[..], initial:"..", transitions:[{from,to,guard?,requiredFields?[]}]}.
/// Retail lifecycles are the seed; tenants add states by config.</summary>
public sealed class WorkflowDefinition : PlatformEntity
{
    public string DocumentType { get; private set; } = "";
    public int VersionNo { get; private set; } = 1;
    public string Status { get; private set; } = "DRAFT"; // DRAFT|ACTIVE|RETIRED
    public string DefinitionJson { get; private set; } = "{}";
    private WorkflowDefinition() { }
    public static Result<WorkflowDefinition> Create(string documentType, int versionNo, string definitionJson)
    {
        if (string.IsNullOrWhiteSpace(documentType)) return Result<WorkflowDefinition>.Failure(Errors.Validation("DocumentType is required."));
        var check = PlatformEngines.ValidateWorkflow(definitionJson);
        if (check.IsFailure) return Result<WorkflowDefinition>.Failure(check.Error!);
        return Result<WorkflowDefinition>.Success(new WorkflowDefinition
        { DocumentType = Req(documentType).ToUpperInvariant(), VersionNo = Math.Max(1, versionNo), DefinitionJson = definitionJson });
    }
    public void Activate() => Status = "ACTIVE";
    public void Retire() => Status = "RETIRED";
}

/// <summary>Extensible reference code (S-E9.14). System codes cannot be deactivated.</summary>
public sealed class ReferenceCode : PlatformEntity
{
    public string ListCode { get; private set; } = "";
    public string Code { get; private set; } = "";
    public string Label { get; private set; } = "";
    public int SortOrder { get; private set; }
    public bool IsActive { get; private set; } = true;
    public bool IsSystem { get; private set; }
    private ReferenceCode() { }
    public static Result<ReferenceCode> Create(string listCode, string code, string label, int sortOrder, bool isSystem)
    {
        if (string.IsNullOrWhiteSpace(listCode) || string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(label))
            return Result<ReferenceCode>.Failure(Errors.Validation("ListCode, Code and Label are required."));
        return Result<ReferenceCode>.Success(new ReferenceCode
        {
            ListCode = Req(listCode).ToUpperInvariant(), Code = Req(code).ToUpperInvariant(),
            Label = Req(label), SortOrder = sortOrder, IsSystem = isSystem,
        });
    }
    public Result Deactivate()
    {
        if (IsSystem) return Result.Failure(Errors.Validation("System reference codes cannot be deactivated."));
        IsActive = false; return Result.Success();
    }
    public void Rename(string label, int sortOrder) { Label = Req(label); SortOrder = sortOrder; }
}

/// <summary>Tenant calendar (S-E9.13): one per tenant.</summary>
public sealed class TenantCalendar : PlatformEntity
{
    public int FiscalYearStartMonth { get; private set; } = 4; // India Apr–Mar default, reversible
    public string CurrencyCode { get; private set; } = "INR";
    public int RoundingPlaces { get; private set; } = 2;
    public string RoundingMode { get; private set; } = "HALF_UP";
    public string TimeZoneId { get; private set; } = "Asia/Kolkata";
    public string LanguageCode { get; private set; } = "en";
    public DateOnly? PeriodLockDate { get; private set; }
    private TenantCalendar() { }
    public static Result<TenantCalendar> Create(int fyStartMonth, string? currency, int roundingPlaces,
        string? roundingMode, string? timeZoneId, string? languageCode, DateOnly? periodLockDate)
    {
        if (fyStartMonth is < 1 or > 12) return Result<TenantCalendar>.Failure(Errors.Validation("FiscalYearStartMonth must be 1..12."));
        if (roundingPlaces is < 0 or > 4) return Result<TenantCalendar>.Failure(Errors.Validation("RoundingPlaces must be 0..4."));
        var mode = string.IsNullOrWhiteSpace(roundingMode) ? "HALF_UP" : Req(roundingMode).ToUpperInvariant();
        if (mode is not ("HALF_UP" or "HALF_EVEN" or "DOWN" or "UP")) return Result<TenantCalendar>.Failure(Errors.Validation("RoundingMode must be HALF_UP, HALF_EVEN, DOWN or UP."));
        return Result<TenantCalendar>.Success(new TenantCalendar
        {
            FiscalYearStartMonth = fyStartMonth, CurrencyCode = string.IsNullOrWhiteSpace(currency) ? "INR" : Req(currency).ToUpperInvariant(),
            RoundingPlaces = roundingPlaces, RoundingMode = mode,
            TimeZoneId = string.IsNullOrWhiteSpace(timeZoneId) ? "Asia/Kolkata" : Req(timeZoneId),
            LanguageCode = string.IsNullOrWhiteSpace(languageCode) ? "en" : Req(languageCode),
            PeriodLockDate = periodLockDate,
        });
    }
    public void UpdateFrom(TenantCalendar other)
    {
        FiscalYearStartMonth = other.FiscalYearStartMonth; CurrencyCode = other.CurrencyCode;
        RoundingPlaces = other.RoundingPlaces; RoundingMode = other.RoundingMode;
        TimeZoneId = other.TimeZoneId; LanguageCode = other.LanguageCode; PeriodLockDate = other.PeriodLockDate;
    }
}

public sealed class FiscalPeriod : PlatformEntity
{
    public string Code { get; private set; } = "";
    public DateOnly StartsOn { get; private set; }
    public DateOnly EndsOn { get; private set; }
    public string Status { get; private set; } = "OPEN"; // OPEN|CLOSED|LOCKED
    private FiscalPeriod() { }
    public static Result<FiscalPeriod> Create(string code, DateOnly startsOn, DateOnly endsOn)
    {
        if (string.IsNullOrWhiteSpace(code) || endsOn < startsOn)
            return Result<FiscalPeriod>.Failure(Errors.Validation("Code required and EndsOn >= StartsOn."));
        return Result<FiscalPeriod>.Success(new FiscalPeriod { Code = Req(code), StartsOn = startsOn, EndsOn = endsOn });
    }
    public Result SetStatus(string status)
    {
        var s = Req(status).ToUpperInvariant();
        if (s is not ("OPEN" or "CLOSED" or "LOCKED")) return Result.Failure(Errors.Validation("Status must be OPEN, CLOSED or LOCKED."));
        if (Status == "LOCKED" && s != "LOCKED") return Result.Failure(Errors.Validation("A LOCKED period cannot be reopened."));
        Status = s; return Result.Success();
    }
    public bool Contains(DateOnly date) => date >= StartsOn && date <= EndsOn;
}

public sealed class TenantTemplateApplication : PlatformEntity
{
    public string TemplateCode { get; private set; } = "";
    public int TemplateVersion { get; private set; }
    public Guid AppliedBy { get; private set; }
    public string Summary { get; private set; } = "";
    private TenantTemplateApplication() { }
    public static TenantTemplateApplication Create(string code, int version, Guid appliedBy, string summary) => new()
    { TemplateCode = Req(code).ToUpperInvariant(), TemplateVersion = version, AppliedBy = appliedBy, Summary = summary };
}

/// <summary>Append-only audit of platform configuration changes.</summary>
public sealed class PlatformConfigAudit : PlatformEntity
{
    public string EntityType { get; private set; } = "";
    public string EntityKey { get; private set; } = "";
    public string Action { get; private set; } = "";
    public Guid? ActorId { get; private set; }
    public string? BeforeValue { get; private set; }
    public string? AfterValue { get; private set; }
    private PlatformConfigAudit() { }
    public static PlatformConfigAudit Create(string entityType, string entityKey, string action,
        Guid? actor, string? before, string? after) => new()
        { EntityType = entityType, EntityKey = entityKey, Action = action, ActorId = actor, BeforeValue = before, AfterValue = after };
}

/// <summary>Data scope grant (S-E9.12): STORE / REGION / WAREHOUSE.</summary>
public sealed class UserDataScope : PlatformEntity
{
    public Guid UserId { get; private set; }
    public string ScopeType { get; private set; } = "STORE";
    public Guid ScopeId { get; private set; }
    private UserDataScope() { }
    public static Result<UserDataScope> Create(Guid userId, string scopeType, Guid scopeId)
    {
        var t = Req(scopeType).ToUpperInvariant();
        if (userId == Guid.Empty || scopeId == Guid.Empty || t is not ("STORE" or "REGION" or "WAREHOUSE"))
            return Result<UserDataScope>.Failure(Errors.Validation("UserId, ScopeId and ScopeType STORE|REGION|WAREHOUSE are required."));
        return Result<UserDataScope>.Success(new UserDataScope { UserId = userId, ScopeType = t, ScopeId = scopeId });
    }
}

/// <summary>Pure platform engines — unit-testable without a database.</summary>
public static class PlatformEngines
{
    public static Result ValidateSettingValue(string valueType, string? value)
    {
        var t = (valueType ?? "").Trim().ToUpperInvariant();
        if (t is not ("BOOL" or "INT" or "DECIMAL" or "STRING" or "JSON"))
            return Result.Failure(Errors.Validation("ValueType must be BOOL, INT, DECIMAL, STRING or JSON."));
        if (value is null) return Result.Failure(Errors.Validation("Value is required."));
        var ok = t switch
        {
            "BOOL" => bool.TryParse(value, out _),
            "INT" => long.TryParse(value, out _),
            "DECIMAL" => decimal.TryParse(value, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out _),
            "JSON" => IsJson(value),
            _ => true,
        };
        return ok ? Result.Success() : Result.Failure(Errors.Validation($"Value '{value}' is not a valid {t}."));
    }
    private static bool IsJson(string v) { try { JsonDocument.Parse(v); return true; } catch { return false; } }

    /// <summary>Store override wins over tenant value; missing key = null (caller
    /// supplies its documented default — never an invented one here).</summary>
    public static TenantSetting? EffectiveSetting(IEnumerable<TenantSetting> settings, string key, Guid? storeId)
    {
        var rows = settings.Where(s => s.Key == key.ToLowerInvariant()).ToList();
        return rows.FirstOrDefault(s => storeId is not null && s.StoreId == storeId)
            ?? rows.FirstOrDefault(s => s.StoreId is null);
    }

    public static string FormatNumber(string prefix, string suffix, int padding, long number, string periodKey, DateOnly on)
    {
        string Expand(string s) => s
            .Replace("{FY}", periodKey, StringComparison.OrdinalIgnoreCase)
            .Replace("{YYYY}", on.Year.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{MM}", on.Month.ToString("00"), StringComparison.OrdinalIgnoreCase);
        return Expand(prefix) + number.ToString().PadLeft(padding, '0') + Expand(suffix);
    }

    /// <summary>Fiscal-year label for a date, e.g. start month 4, 2026-12-20 → "2026-27".</summary>
    public static string FiscalYearLabel(DateOnly date, int startMonth)
    {
        var startYear = date.Month >= startMonth ? date.Year : date.Year - 1;
        return startMonth == 1 ? startYear.ToString() : $"{startYear}-{(startYear + 1) % 100:00}";
    }

    public static string PeriodKeyFor(string resetPolicy, DateOnly date, int fyStartMonth) => resetPolicy switch
    {
        "MONTHLY" => $"{date.Year}-{date.Month:00}",
        "FISCAL_YEAR" => FiscalYearLabel(date, fyStartMonth),
        _ => "ALL",
    };

    /// <summary>12 monthly periods of a fiscal year starting in startMonth.</summary>
    public static IReadOnlyList<(string Code, DateOnly From, DateOnly To)> FiscalPeriods(int fyStartYear, int startMonth)
    {
        var list = new List<(string, DateOnly, DateOnly)>();
        for (var i = 0; i < 12; i++)
        {
            var from = new DateOnly(fyStartYear, startMonth, 1).AddMonths(i);
            list.Add(($"{from.Year}-{from.Month:00}", from, from.AddMonths(1).AddDays(-1)));
        }
        return list;
    }

    /// <summary>Posting gate shared by Finance/GST/Planning (S-E9.13): a date on/before
    /// the lock date, or inside a CLOSED/LOCKED period, cannot be posted to.</summary>
    public static Result PostingAllowed(DateOnly date, DateOnly? lockDate, IEnumerable<FiscalPeriod> periods)
    {
        if (lockDate is { } locked && date <= locked)
            return Result.Failure(Errors.Validation($"Posting date {date} is on/before the period lock date {locked}."));
        var period = periods.FirstOrDefault(p => p.Contains(date));
        if (period is not null && period.Status != "OPEN")
            return Result.Failure(Errors.Validation($"Period {period.Code} is {period.Status}; posting is blocked."));
        return Result.Success();
    }

    /// <summary>Narrowest covering chain wins (highest MinAmount, then smallest band).</summary>
    public static ApprovalChain? SelectChain(IEnumerable<ApprovalChain> chains, string documentType, decimal amount) =>
        chains.Where(c => c.DocumentType == documentType.ToUpperInvariant() && c.Covers(amount))
            .OrderByDescending(c => c.MinAmount)
            .ThenBy(c => c.MaxAmount ?? decimal.MaxValue)
            .FirstOrDefault();

    public static Result ValidateWorkflow(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Result.Failure(Errors.Validation("Workflow definition JSON is required."));
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("states", out var states) || states.ValueKind != JsonValueKind.Array || states.GetArrayLength() == 0)
                return Result.Failure(Errors.Validation("Workflow needs a non-empty states array."));
            var names = states.EnumerateArray().Select(s => s.GetString() ?? "").ToList();
            if (names.Any(string.IsNullOrWhiteSpace) || names.Distinct().Count() != names.Count)
                return Result.Failure(Errors.Validation("Workflow states must be unique and non-empty."));
            if (!root.TryGetProperty("initial", out var initial) || !names.Contains(initial.GetString() ?? ""))
                return Result.Failure(Errors.Validation("Workflow initial state must be one of states."));
            if (root.TryGetProperty("transitions", out var transitions))
            {
                foreach (var t in transitions.EnumerateArray())
                {
                    var from = t.TryGetProperty("from", out var f) ? f.GetString() : null;
                    var to = t.TryGetProperty("to", out var u) ? u.GetString() : null;
                    if (from is null || to is null || !names.Contains(from) || !names.Contains(to))
                        return Result.Failure(Errors.Validation($"Transition {from}->{to} references an unknown state."));
                }
            }
            return Result.Success();
        }
        catch (JsonException ex) { return Result.Failure(Errors.Validation($"Workflow JSON is invalid: {ex.Message}")); }
    }

    /// <summary>Is a transition allowed, and are its required fields present?</summary>
    public static Result CanTransition(string definitionJson, string from, string to, IReadOnlyCollection<string>? presentFields)
    {
        var valid = ValidateWorkflow(definitionJson);
        if (valid.IsFailure) return valid;
        using var doc = JsonDocument.Parse(definitionJson);
        if (!doc.RootElement.TryGetProperty("transitions", out var transitions))
            return Result.Failure(Errors.Validation("Workflow has no transitions."));
        foreach (var t in transitions.EnumerateArray())
        {
            if (t.GetProperty("from").GetString() == from && t.GetProperty("to").GetString() == to)
            {
                if (t.TryGetProperty("requiredFields", out var req))
                {
                    var missing = req.EnumerateArray().Select(r => r.GetString() ?? "")
                        .Where(r => presentFields is null || !presentFields.Contains(r)).ToList();
                    if (missing.Count > 0)
                        return Result.Failure(Errors.Validation(
                            $"Transition {from}->{to} requires fields: {string.Join(", ", missing)}."));
                }
                return Result.Success();
            }
        }
        return Result.Failure(Errors.Validation($"Transition {from}->{to} is not defined in this workflow."));
    }

    /// <summary>Slice A workflow wiring: does this definition govern
    /// approval (a transition into APPROVED), and what fields does it
    /// require? Null = workflow does not govern approval for this
    /// document type (approval chain alone decides).</summary>
    public static (string From, IReadOnlyList<string> RequiredFields)?
        ApprovalTransition(string definitionJson)
    {
        if (ValidateWorkflow(definitionJson).IsFailure) return null;
        using var doc = JsonDocument.Parse(definitionJson);
        if (!doc.RootElement.TryGetProperty("transitions", out var transitions))
            return null;
        foreach (var t in transitions.EnumerateArray())
        {
            if (t.TryGetProperty("to", out var to) && to.GetString() == "APPROVED"
                && t.TryGetProperty("from", out var from))
            {
                var required = t.TryGetProperty("requiredFields", out var req)
                    ? req.EnumerateArray().Select(r => r.GetString() ?? "")
                        .Where(r => r.Length > 0).ToList()
                    : new List<string>();
                return (from.GetString() ?? "", required);
            }
        }
        return null;
    }

    /// <summary>Empty scope set = unrestricted only when the caller holds an
    /// unrestricted permission; the engine itself fails closed.</summary>
    public static bool ScopeAllows(IEnumerable<UserDataScope> scopes, string scopeType, Guid scopeId, bool unrestricted) =>
        unrestricted || scopes.Any(s => s.ScopeType == scopeType.ToUpperInvariant() && s.ScopeId == scopeId);
}

/// <summary>Industry template packs as DATA (S-E9.10). Retail is the default and
/// preserves current behaviour. Other packs seed configuration only — they do
/// not claim vertical functionality that is not built.</summary>
public static class IndustryTemplates
{
    public sealed record SettingSeed(string Key, string Category, string ValueType, string Value, bool IsFlag);
    public sealed record NumberingSeed(string DocumentType, string Prefix, int Padding, string ResetPolicy);
    public sealed record TemplateDef(string Code, string Name, int Version, string Description,
        IReadOnlyList<SettingSeed> Settings, IReadOnlyDictionary<string, string> Labels,
        IReadOnlyList<NumberingSeed> Numbering, IReadOnlyList<(string List, string Code, string Label)> ReferenceCodes,
        IReadOnlyDictionary<string, string> Workflows);

    private static SettingSeed Flag(string key, bool on) => new(key, "FEATURES", "BOOL", on ? "true" : "false", true);
    private static readonly IReadOnlyDictionary<string, string> RetailWorkflows = new Dictionary<string, string>
    {
        ["PURCHASE_ORDER"] = """{"states":["DRAFT","PENDING_APPROVAL","APPROVED","RECEIVED","CLOSED","CANCELLED"],"initial":"DRAFT","transitions":[{"from":"DRAFT","to":"PENDING_APPROVAL"},{"from":"PENDING_APPROVAL","to":"APPROVED","requiredFields":["approverId"]},{"from":"APPROVED","to":"RECEIVED"},{"from":"RECEIVED","to":"CLOSED"},{"from":"DRAFT","to":"CANCELLED"},{"from":"APPROVED","to":"CANCELLED"}]}""",
        ["POS_SALE"] = """{"states":["DRAFT","HELD","COMPLETED","VOIDED","RETURNED"],"initial":"DRAFT","transitions":[{"from":"DRAFT","to":"HELD"},{"from":"HELD","to":"DRAFT"},{"from":"DRAFT","to":"COMPLETED"},{"from":"COMPLETED","to":"VOIDED","requiredFields":["voidReason","approverId"]},{"from":"COMPLETED","to":"RETURNED"}]}""",
        ["RETURN"] = """{"states":["RECEIVED","INSPECTED","RESTOCKED","DISPOSED","REFUNDED","EXCHANGED"],"initial":"RECEIVED","transitions":[{"from":"RECEIVED","to":"INSPECTED"},{"from":"INSPECTED","to":"RESTOCKED"},{"from":"INSPECTED","to":"DISPOSED"},{"from":"RESTOCKED","to":"REFUNDED"},{"from":"DISPOSED","to":"REFUNDED"},{"from":"INSPECTED","to":"EXCHANGED"}]}""",
        ["STOCK_ADJUSTMENT"] = """{"states":["DRAFT","PENDING_APPROVAL","APPROVED","POSTED","REJECTED"],"initial":"DRAFT","transitions":[{"from":"DRAFT","to":"PENDING_APPROVAL"},{"from":"PENDING_APPROVAL","to":"APPROVED","requiredFields":["approverId"]},{"from":"PENDING_APPROVAL","to":"REJECTED"},{"from":"APPROVED","to":"POSTED"}]}""",
    };
    private static List<NumberingSeed> BaseNumbering() => new()
    {
        new("POS_INVOICE", "INV/{FY}/", 6, "FISCAL_YEAR"), new("ORDER_INVOICE", "OINV/{FY}/", 6, "FISCAL_YEAR"),
        new("PURCHASE_ORDER", "PO/{FY}/", 6, "FISCAL_YEAR"), new("GRN", "GRN/{FY}/", 6, "FISCAL_YEAR"),
        new("RETURN", "RET/{FY}/", 6, "FISCAL_YEAR"), new("TRANSFER", "TRF/{FY}/", 6, "FISCAL_YEAR"),
        new("CREDIT_NOTE", "CN/{FY}/", 6, "FISCAL_YEAR"),
    };
    private static List<(string, string, string)> BaseReference() => new()
    {
        ("RETURN_REASON", "DAMAGED", "Damaged"), ("RETURN_REASON", "WRONG_ITEM", "Wrong item"),
        ("RETURN_REASON", "CHANGED_MIND", "Changed mind"), ("ADJUSTMENT_REASON", "DAMAGE", "Damage"),
        ("ADJUSTMENT_REASON", "THEFT", "Theft / shrinkage"), ("ADJUSTMENT_REASON", "COUNT_CORRECTION", "Count correction"),
        ("DISCOUNT_REASON", "PROMO", "Promotion"), ("DISCOUNT_REASON", "DAMAGED_PACK", "Damaged pack"),
        ("DISCOUNT_REASON", "LOYALTY", "Loyalty"),
    };
    private static Dictionary<string, string> Labels(string store, string sku, string customer) => new()
    { ["store"] = store, ["sku"] = sku, ["customer"] = customer, ["till"] = "Till", ["warehouse"] = "Warehouse" };

    public static readonly IReadOnlyList<TemplateDef> All = new List<TemplateDef>
    {
        new("RETAIL", "Retail (default)", 1, "Seed configuration matching current Anaya retail behaviour.",
            new[] { Flag("features.pos", true), Flag("features.loyalty", true), Flag("features.handheld_scanning", true),
                    Flag("features.batch_tracking", true), Flag("features.serial_tracking", false),
                    Flag("features.variant_matrix", true), Flag("features.weight_plu", false),
                    Flag("features.production", false), Flag("features.expiry_tracking", true) },
            Labels("Store", "SKU", "Customer"), BaseNumbering(), BaseReference(), RetailWorkflows),
        new("GROCERY", "Grocery", 1, "Seed config: weight/PLU + expiry emphasised. Configuration only.",
            new[] { Flag("features.pos", true), Flag("features.loyalty", true), Flag("features.handheld_scanning", true),
                    Flag("features.batch_tracking", true), Flag("features.serial_tracking", false),
                    Flag("features.variant_matrix", false), Flag("features.weight_plu", true),
                    Flag("features.production", false), Flag("features.expiry_tracking", true) },
            Labels("Shop", "Item", "Customer"), BaseNumbering(), BaseReference(), RetailWorkflows),
        new("APPAREL", "Apparel", 1, "Seed config: variant matrix emphasised. Configuration only.",
            new[] { Flag("features.pos", true), Flag("features.loyalty", true), Flag("features.handheld_scanning", true),
                    Flag("features.batch_tracking", false), Flag("features.serial_tracking", false),
                    Flag("features.variant_matrix", true), Flag("features.weight_plu", false),
                    Flag("features.production", false), Flag("features.expiry_tracking", false) },
            Labels("Store", "Style / SKU", "Customer"), BaseNumbering(), BaseReference(), RetailWorkflows),
        new("PHARMA", "Pharma", 1, "Seed config: batch/expiry emphasised. Configuration only — no regulatory claim.",
            new[] { Flag("features.pos", true), Flag("features.loyalty", false), Flag("features.handheld_scanning", true),
                    Flag("features.batch_tracking", true), Flag("features.serial_tracking", true),
                    Flag("features.variant_matrix", false), Flag("features.weight_plu", false),
                    Flag("features.production", false), Flag("features.expiry_tracking", true) },
            Labels("Pharmacy", "Medicine / SKU", "Patient / Customer"), BaseNumbering(), BaseReference(), RetailWorkflows),
        new("MANUFACTURING", "Manufacturing", 1, "Seed config: production flag on. Configuration only.",
            new[] { Flag("features.pos", false), Flag("features.loyalty", false), Flag("features.handheld_scanning", true),
                    Flag("features.batch_tracking", true), Flag("features.serial_tracking", true),
                    Flag("features.variant_matrix", true), Flag("features.weight_plu", false),
                    Flag("features.production", true), Flag("features.expiry_tracking", false) },
            Labels("Plant / Store", "Item", "Customer"), BaseNumbering(), BaseReference(), RetailWorkflows),
        new("DISTRIBUTION", "Distribution", 1, "Seed config: warehouse/transfer emphasised. Configuration only.",
            new[] { Flag("features.pos", false), Flag("features.loyalty", false), Flag("features.handheld_scanning", true),
                    Flag("features.batch_tracking", true), Flag("features.serial_tracking", false),
                    Flag("features.variant_matrix", false), Flag("features.weight_plu", false),
                    Flag("features.production", false), Flag("features.expiry_tracking", true) },
            Labels("Depot", "SKU", "Dealer / Customer"), BaseNumbering(), BaseReference(), RetailWorkflows),
    };

    public static TemplateDef? Find(string code) =>
        All.FirstOrDefault(t => t.Code == code.Trim().ToUpperInvariant());
}
