using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Application.Services;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Queries.Definitions;

/// <summary>One report definition by its D8 id (R01–R24). Unknown id → 404.</summary>
public sealed record GetReportDefinitionQuery(string ReportId)
    : IQuery<ReportDefinitionResponse>;

public sealed class GetReportDefinitionQueryValidator : AbstractValidator<GetReportDefinitionQuery>
{
    public GetReportDefinitionQueryValidator()
    {
        RuleFor(x => x.ReportId).NotEmpty().MaximumLength(8);
    }
}

public sealed class GetReportDefinitionQueryHandler
    : IRequestHandler<GetReportDefinitionQuery, Result<ReportDefinitionResponse>>
{
    private readonly IReportDefinitionRepository _reports;
    private readonly DefinitionSeeder _seeder;
    private readonly ITenantProvider _tenant;

    public GetReportDefinitionQueryHandler(IReportDefinitionRepository reports,
        DefinitionSeeder seeder, ITenantProvider tenant)
    {
        _reports = reports;
        _seeder = seeder;
        _tenant = tenant;
    }

    public async Task<Result<ReportDefinitionResponse>> Handle(GetReportDefinitionQuery query,
        CancellationToken ct)
    {
        var seeded = await _seeder.EnsureSeededAsync(_tenant.TenantId, ct);
        if (seeded.IsFailure)
        {
            return Result<ReportDefinitionResponse>.Failure(seeded.Error!);
        }

        var definition = await _reports.GetByReportIdAsync(query.ReportId, ct);
        if (definition is null)
        {
            return Result<ReportDefinitionResponse>.Failure(
                Errors.NotFound($"Report definition {query.ReportId}"));
        }

        return Result<ReportDefinitionResponse>.Success(ReportDefinitionResponse.From(definition));
    }
}
