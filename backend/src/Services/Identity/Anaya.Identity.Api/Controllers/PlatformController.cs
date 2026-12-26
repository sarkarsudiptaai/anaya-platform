using System.Security.Claims;
using Anaya.Identity.Application.Platform;
using Anaya.Shared.Kernel;
using Anaya.Shared.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Anaya.Identity.Api.Controllers;

/// <summary>
/// Slice 11 domain-agnostic platform (E9): tenant config/feature flags,
/// terminology labels, numbering series + allocation/gap audit, approval
/// chains/requests, workflows, reference data, tenant calendar/periods,
/// industry templates, data scopes, config audit.
/// Reads: platform.config.read (all roles). Writes: platform.config.manage.
/// Approval decisions: platform.approval.act. Actor always from JWT sub.
/// </summary>
[Route("api/platform")]
public sealed class PlatformController(ISender sender) : ApiControllerBase
{
    private Guid? ActorId => Guid.TryParse(
        User.FindFirst("sub")?.Value ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
    private Guid RequiredActor => ActorId ?? Guid.Empty;

    public sealed record UpsertSettingRequest(string Key, string? Category, string ValueType, string Value,
        Guid? StoreId, bool IsFeatureFlag, string? Description);
    public sealed record UpsertLabelRequest(string LabelKey, string? Locale, string Label);
    public sealed record CreateSeriesRequest(string DocumentType, Guid? StoreId, string? Prefix, string? Suffix,
        int Padding = 6, string? ResetPolicy = null, int OfflineBlockSize = 50, long StartAt = 1);
    public sealed record AllocateRequest(string DocumentType, Guid? StoreId, int Count = 1,
        string Purpose = "ISSUE", string? DeviceRef = null, DateOnly? OnDate = null);
    public sealed record ReportUsedRequest(long UsedUpTo);
    public sealed record CreateChainRequest(string DocumentType, decimal MinAmount, decimal? MaxAmount,
        string? Mode, int SlaHours, IReadOnlyList<ApprovalStepInput> Steps);
    public sealed record RequestApprovalRequest(string DocumentType, string DocumentId, decimal Amount, string? Reason);
    public sealed record DecideRequest(string Decision, string? Reason);
    public sealed record DelegateRequest(Guid ToUserId);
    public sealed record CreateWorkflowRequest(string DocumentType, string DefinitionJson, bool Activate = true);
    public sealed record CheckTransitionRequest(string DocumentType, string From, string To, IReadOnlyList<string>? PresentFields);
    public sealed record UpsertReferenceRequest(string ListCode, string Code, string Label, int SortOrder = 0);
    public sealed record UpsertCalendarRequest(int FiscalYearStartMonth, string? CurrencyCode, int RoundingPlaces,
        string? RoundingMode, string? TimeZoneId, string? LanguageCode, DateOnly? PeriodLockDate);
    public sealed record GeneratePeriodsRequest(int FiscalYearStartYear);
    public sealed record PeriodStatusRequest(string Status);
    public sealed record ApplyTemplateRequest(string TemplateCode);
    public sealed record GrantScopeRequest(Guid UserId, string ScopeType, Guid ScopeId);

    [HttpGet("config/effective"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<EffectiveConfigDto>> Effective([FromQuery] Guid? storeId, [FromQuery] string? locale, CancellationToken ct)
        => ToActionResult(await sender.Send(new GetEffectiveConfigQuery(storeId, locale), ct));

    [HttpGet("settings"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<PagedResult<SettingDto>>> Settings([FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        [FromQuery] string? category = null, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListSettingsQuery(new PaginationParams(page, pageSize), category), ct));

    [HttpPut("settings"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<SettingDto>> UpsertSetting([FromBody] UpsertSettingRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new UpsertSettingCommand(r.Key, r.Category, r.ValueType, r.Value,
            r.StoreId, r.IsFeatureFlag, r.Description, ActorId), ct));

    [HttpGet("labels"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<IReadOnlyList<LabelDto>>> Labels([FromQuery] string? locale, CancellationToken ct)
        => ToActionResult(await sender.Send(new ListLabelsQuery(locale), ct));

    [HttpPut("labels"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<LabelDto>> UpsertLabel([FromBody] UpsertLabelRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new UpsertLabelCommand(r.LabelKey, r.Locale, r.Label, ActorId), ct));

    [HttpGet("numbering/series"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<PagedResult<NumberingSeriesDto>>> Series([FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListNumberingSeriesQuery(new PaginationParams(page, pageSize)), ct));

    [HttpPost("numbering/series"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<NumberingSeriesDto>> CreateSeries([FromBody] CreateSeriesRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new CreateNumberingSeriesCommand(r.DocumentType, r.StoreId, r.Prefix,
            r.Suffix, r.Padding, r.ResetPolicy, r.OfflineBlockSize, r.StartAt, ActorId), ct));

    [HttpPost("numbering/allocate"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<AllocatedNumberDto>> Allocate([FromBody] AllocateRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new AllocateNumberCommand(r.DocumentType, r.StoreId, r.Count,
            r.Purpose, r.DeviceRef, r.OnDate, ActorId), ct));

    [HttpPost("numbering/allocations/{id:guid}/report-used"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<NumberingGapDto>> ReportUsed(Guid id, [FromBody] ReportUsedRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new ReportNumberingUsedCommand(id, r.UsedUpTo, ActorId), ct));

    [HttpGet("numbering/gaps"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<IReadOnlyList<NumberingGapDto>>> Gaps([FromQuery] string? documentType, CancellationToken ct)
        => ToActionResult(await sender.Send(new ListNumberingGapsQuery(documentType), ct));

    [HttpGet("approvals/chains"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<IReadOnlyList<ApprovalChainDto>>> Chains([FromQuery] string? documentType, CancellationToken ct)
        => ToActionResult(await sender.Send(new ListApprovalChainsQuery(documentType), ct));

    [HttpPost("approvals/chains"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<ApprovalChainDto>> CreateChain([FromBody] CreateChainRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new CreateApprovalChainCommand(r.DocumentType, r.MinAmount, r.MaxAmount,
            r.Mode, r.SlaHours, r.Steps, ActorId), ct));

    [HttpGet("approvals/requests"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<PagedResult<ApprovalRequestDto>>> Requests([FromQuery] int page = 1,
        [FromQuery] int pageSize = 50, [FromQuery] string? status = null, [FromQuery] bool overdueOnly = false, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListApprovalRequestsQuery(new PaginationParams(page, pageSize), status, overdueOnly), ct));

    [HttpPost("approvals/requests"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<ApprovalRequestDto>> RequestApproval([FromBody] RequestApprovalRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new RequestApprovalCommand(r.DocumentType, r.DocumentId, r.Amount, r.Reason, RequiredActor), ct));

    [HttpPost("approvals/requests/{id:guid}/decide"), RequirePermission("platform.approval.act")]
    public async Task<ActionResult<ApprovalRequestDto>> Decide(Guid id, [FromBody] DecideRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new DecideApprovalCommand(id, r.Decision, r.Reason, RequiredActor,
            User.Claims.Where(c => c.Type == "perm").Select(c => c.Value).ToList(),
            User.Claims.Where(c => c.Type is "role" or ClaimTypes.Role).Select(c => c.Value).ToList()), ct));

    [HttpPost("approvals/requests/{id:guid}/delegate"), RequirePermission("platform.approval.act")]
    public async Task<ActionResult<ApprovalRequestDto>> Delegate(Guid id, [FromBody] DelegateRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new DelegateApprovalCommand(id, r.ToUserId, RequiredActor), ct));

    [HttpPost("approvals/requests/{id:guid}/cancel"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<ApprovalRequestDto>> Cancel(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(new CancelApprovalCommand(id, RequiredActor), ct));

    [HttpGet("workflows"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<IReadOnlyList<WorkflowDto>>> Workflows([FromQuery] string? documentType, CancellationToken ct)
        => ToActionResult(await sender.Send(new ListWorkflowsQuery(documentType), ct));

    [HttpPost("workflows"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<WorkflowDto>> CreateWorkflow([FromBody] CreateWorkflowRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new CreateWorkflowCommand(r.DocumentType, r.DefinitionJson, r.Activate, ActorId), ct));

    [HttpPost("workflows/check-transition"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<bool>> CheckTransition([FromBody] CheckTransitionRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new CheckWorkflowTransitionQuery(r.DocumentType, r.From, r.To, r.PresentFields), ct));

    [HttpGet("reference-codes"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<IReadOnlyList<ReferenceCodeDto>>> ReferenceCodes([FromQuery] string? listCode,
        [FromQuery] bool activeOnly = true, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListReferenceCodesQuery(listCode, activeOnly), ct));

    [HttpPut("reference-codes"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<ReferenceCodeDto>> UpsertReference([FromBody] UpsertReferenceRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new UpsertReferenceCodeCommand(r.ListCode, r.Code, r.Label, r.SortOrder, ActorId), ct));

    [HttpPost("reference-codes/{id:guid}/deactivate"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<ReferenceCodeDto>> DeactivateReference(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(new DeactivateReferenceCodeCommand(id, ActorId), ct));

    [HttpGet("calendar"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<CalendarDto>> Calendar(CancellationToken ct)
        => ToActionResult(await sender.Send(new GetCalendarQuery(), ct));

    [HttpPut("calendar"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<CalendarDto>> UpsertCalendar([FromBody] UpsertCalendarRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new UpsertCalendarCommand(r.FiscalYearStartMonth, r.CurrencyCode,
            r.RoundingPlaces, r.RoundingMode, r.TimeZoneId, r.LanguageCode, r.PeriodLockDate, ActorId), ct));

    [HttpGet("calendar/periods"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<IReadOnlyList<FiscalPeriodDto>>> Periods(CancellationToken ct)
        => ToActionResult(await sender.Send(new ListFiscalPeriodsQuery(), ct));

    [HttpPost("calendar/periods/generate"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<IReadOnlyList<FiscalPeriodDto>>> GeneratePeriods([FromBody] GeneratePeriodsRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new GenerateFiscalPeriodsCommand(r.FiscalYearStartYear, ActorId), ct));

    [HttpPost("calendar/periods/{id:guid}/status"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<FiscalPeriodDto>> PeriodStatus(Guid id, [FromBody] PeriodStatusRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new SetFiscalPeriodStatusCommand(id, r.Status, ActorId), ct));

    [HttpGet("calendar/posting-allowed"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<bool>> PostingAllowed([FromQuery] DateOnly date, CancellationToken ct)
        => ToActionResult(await sender.Send(new CheckPostingAllowedQuery(date), ct));

    [HttpGet("templates"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<IReadOnlyList<TemplateDto>>> Templates(CancellationToken ct)
        => ToActionResult(await sender.Send(new ListTemplatesQuery(), ct));

    [HttpPost("templates/apply"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<ApplyTemplateResultDto>> ApplyTemplate([FromBody] ApplyTemplateRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new ApplyTemplateCommand(r.TemplateCode, RequiredActor), ct));

    [HttpGet("data-scopes"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<IReadOnlyList<DataScopeDto>>> Scopes([FromQuery] Guid? userId, CancellationToken ct)
        => ToActionResult(await sender.Send(new ListDataScopesQuery(userId), ct));

    [HttpPost("data-scopes"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<DataScopeDto>> GrantScope([FromBody] GrantScopeRequest r, CancellationToken ct)
        => ToActionResult(await sender.Send(new GrantDataScopeCommand(r.UserId, r.ScopeType, r.ScopeId, ActorId), ct));

    [HttpDelete("data-scopes/{id:guid}"), RequirePermission("platform.config.manage")]
    public async Task<ActionResult<bool>> RevokeScope(Guid id, CancellationToken ct)
        => ToActionResult(await sender.Send(new RevokeDataScopeCommand(id, ActorId), ct));

    [HttpGet("audit"), RequirePermission("platform.config.read")]
    public async Task<ActionResult<PagedResult<AuditDto>>> Audit([FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        [FromQuery] string? entityType = null, CancellationToken ct = default)
        => ToActionResult(await sender.Send(new ListPlatformAuditQuery(new PaginationParams(page, pageSize), entityType), ct));
}
