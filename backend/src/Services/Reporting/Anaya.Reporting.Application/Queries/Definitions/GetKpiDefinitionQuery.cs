using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Queries.Definitions;

/// <summary>One KPI definition by its D8 id (K01–K52). Unknown id → 404.</summary>
public sealed record GetKpiDefinitionQuery(string KpiId)
    : IQuery<KpiDefinitionResponse>;

public sealed class GetKpiDefinitionQueryValidator : AbstractValidator<GetKpiDefinitionQuery>
{
    public GetKpiDefinitionQueryValidator()
    {
        RuleFor(x => x.KpiId).NotEmpty().MaximumLength(8);
    }
}

public sealed class GetKpiDefinitionQueryHandler
    : IRequestHandler<GetKpiDefinitionQuery, Result<KpiDefinitionResponse>>
{
    private readonly IKpiDefinitionRepository _kpis;
    private readonly DefinitionSeeder _seeder;
    private readonly ITenantProvider _tenant;

    public GetKpiDefinitionQueryHandler(IKpiDefinitionRepository kpis,
        DefinitionSeeder seeder, ITenantProvider tenant)
    {
        _kpis = kpis;
        _seeder = seeder;
        _tenant = tenant;
    }

    public async Task<Result<KpiDefinitionResponse>> Handle(GetKpiDefinitionQuery query,
        CancellationToken ct)
    {
        var seeded = await _seeder.EnsureSeededAsync(_tenant.TenantId, ct);
        if (seeded.IsFailure)
        {
            return Result<KpiDefinitionResponse>.Failure(seeded.Error!);
        }

        var definition = await _kpis.GetByKpiIdAsync(query.KpiId, ct);
        if (definition is null)
        {
            return Result<KpiDefinitionResponse>.Failure(
                Errors.NotFound($"KPI definition {query.KpiId}"));
        }

        return Result<KpiDefinitionResponse>.Success(KpiDefinitionResponse.From(definition));
    }
}
