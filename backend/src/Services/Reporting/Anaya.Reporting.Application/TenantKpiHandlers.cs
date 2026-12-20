using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Reporting.Application;

/// <summary>Slice 11 tenant KPI definitions (S-E9.15): CRUD + compute from
/// stored KPI components for a period + CSV export-now. Component map keys:
/// "K08.netSales" (KPI-scoped), "netSales" (bare, first writer wins),
/// "K08.value". Missing components fail closed with the component named.</summary>
public sealed record TenantKpiDto(Guid Id, string Code, string Name, string Formula,
    IReadOnlyList<string> Dimensions, string? Unit, string? ExportSchedule, bool IsActive,
    IReadOnlyList<string> Components)
{
    public static TenantKpiDto From(TenantKpiDefinition k) => new(k.Id, k.Code, k.Name, k.Formula,
        k.Dimensions, k.Unit, k.ExportSchedule, k.IsActive, KpiFormulaEngine.Identifiers(k.Formula));
}
public sealed record TenantKpiComputeDto(string Code, string Period, decimal Value, string? Unit,
    IReadOnlyDictionary<string, decimal> ComponentsUsed);

public sealed record CreateTenantKpiCommand(string Code, string Name, string Formula,
    IReadOnlyList<string>? Dimensions, string? Unit, string? ExportSchedule) : ICommand<TenantKpiDto>;
public sealed record UpdateTenantKpiCommand(Guid Id, string Name, string Formula,
    IReadOnlyList<string>? Dimensions, string? Unit, string? ExportSchedule) : ICommand<TenantKpiDto>;
public sealed record ListTenantKpisQuery(PaginationParams Pagination) : IQuery<PagedResult<TenantKpiDto>>;
public sealed record ComputeTenantKpiQuery(string Code, string Period) : IQuery<TenantKpiComputeDto>;
public sealed record ExportTenantKpiQuery(string Code, IReadOnlyList<string> Periods) : IQuery<string>;

public sealed class CreateTenantKpiHandler(ITenantKpiDefinitionRepository kpis, IUnitOfWork uow)
    : IRequestHandler<CreateTenantKpiCommand, Result<TenantKpiDto>>
{
    public async Task<Result<TenantKpiDto>> Handle(CreateTenantKpiCommand cmd, CancellationToken ct)
    {
        if (await kpis.GetByCodeAsync(cmd.Code, ct) is not null)
            return Result<TenantKpiDto>.Failure(Errors.Conflict($"Tenant KPI '{cmd.Code}' already exists."));
        var created = TenantKpiDefinition.Create(cmd.Code, cmd.Name, cmd.Formula, cmd.Dimensions,
            cmd.Unit, cmd.ExportSchedule);
        if (created.IsFailure) return Result<TenantKpiDto>.Failure(created.Error!);
        kpis.Add(created.Value!);
        await uow.SaveChangesAsync(ct);
        return Result<TenantKpiDto>.Success(TenantKpiDto.From(created.Value!));
    }
}

public sealed class UpdateTenantKpiHandler(ITenantKpiDefinitionRepository kpis, IUnitOfWork uow)
    : IRequestHandler<UpdateTenantKpiCommand, Result<TenantKpiDto>>
{
    public async Task<Result<TenantKpiDto>> Handle(UpdateTenantKpiCommand cmd, CancellationToken ct)
    {
        var kpi = await kpis.GetByIdAsync(cmd.Id, ct);
        if (kpi is null) return Result<TenantKpiDto>.Failure(Errors.NotFound($"Tenant KPI {cmd.Id}"));
        var r = kpi.Update(cmd.Name, cmd.Formula, cmd.Dimensions, cmd.Unit, cmd.ExportSchedule);
        if (r.IsFailure) return Result<TenantKpiDto>.Failure(r.Error!);
        kpis.Update(kpi);
        await uow.SaveChangesAsync(ct);
        return Result<TenantKpiDto>.Success(TenantKpiDto.From(kpi));
    }
}

public sealed class ListTenantKpisHandler(ITenantKpiDefinitionRepository kpis)
    : IRequestHandler<ListTenantKpisQuery, Result<PagedResult<TenantKpiDto>>>
{
    public async Task<Result<PagedResult<TenantKpiDto>>> Handle(ListTenantKpisQuery q, CancellationToken ct)
    {
        var page = await kpis.ListAsync(null, q.Pagination, ct);
        return Result<PagedResult<TenantKpiDto>>.Success(new PagedResult<TenantKpiDto>(
            page.Items.Select(TenantKpiDto.From).ToList(), page.Page, page.PageSize, page.Total));
    }
}

public abstract class TenantKpiComputeBase(ITenantKpiDefinitionRepository kpis, IKpiValueRepository values)
{
    protected async Task<Result<TenantKpiComputeDto>> ComputeAsync(string code, string period, CancellationToken ct)
    {
        var kpi = await kpis.GetByCodeAsync(code, ct);
        if (kpi is null) return Result<TenantKpiComputeDto>.Failure(Errors.NotFound($"Tenant KPI {code}"));
        if (!kpi.IsActive) return Result<TenantKpiComputeDto>.Failure(Errors.Validation($"Tenant KPI {code} is inactive."));
        var rows = await values.ListAsync(v => v.Period == period, new PaginationParams(1, 100), ct);
        var map = new Dictionary<string, decimal>();
        foreach (var row in rows.Items)
        {
            foreach (var (component, value) in row.Components)
            {
                map[$"{row.KpiId}.{component}"] = value;
                map.TryAdd(component, value);
            }
            if (row.Value is { } v) map[$"{row.KpiId}.value"] = v;
        }
        var evaluated = KpiFormulaEngine.Evaluate(kpi.Formula, map);
        if (evaluated.IsFailure) return Result<TenantKpiComputeDto>.Failure(evaluated.Error!);
        var used = KpiFormulaEngine.Identifiers(kpi.Formula)
            .Where(map.ContainsKey).ToDictionary(id => id, id => map[id]);
        return Result<TenantKpiComputeDto>.Success(
            new TenantKpiComputeDto(kpi.Code, period, evaluated.Value, kpi.Unit, used));
    }
}

public sealed class ComputeTenantKpiHandler(ITenantKpiDefinitionRepository kpis, IKpiValueRepository values)
    : TenantKpiComputeBase(kpis, values), IRequestHandler<ComputeTenantKpiQuery, Result<TenantKpiComputeDto>>
{
    public Task<Result<TenantKpiComputeDto>> Handle(ComputeTenantKpiQuery q, CancellationToken ct)
        => ComputeAsync(q.Code, q.Period, ct);
}

public sealed class ExportTenantKpiHandler(ITenantKpiDefinitionRepository kpis, IKpiValueRepository values)
    : TenantKpiComputeBase(kpis, values), IRequestHandler<ExportTenantKpiQuery, Result<string>>
{
    public async Task<Result<string>> Handle(ExportTenantKpiQuery q, CancellationToken ct)
    {
        var lines = new List<string> { "kpi,period,value,unit" };
        foreach (var period in q.Periods)
        {
            var computed = await ComputeAsync(q.Code, period, ct);
            lines.Add(computed.IsSuccess
                ? $"{q.Code},{period},{computed.Value!.Value},{computed.Value.Unit}"
                : $"{q.Code},{period},,error: {computed.Error!.Message.Replace(",", ";")}");
        }
        return Result<string>.Success(string.Join("\n", lines));
    }
}
