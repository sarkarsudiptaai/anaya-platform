using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Queries.KpiValues;

/// <summary>
/// One computed KPI value, by (kpiId, period, dimensions). No row yet
/// for the key → 404 (a KPI with no events in the period has no value
/// row; that is not an error in the data, it is an empty period).
/// </summary>
public sealed record GetKpiValueQuery(string KpiId, string Period, KpiDimensions Dimensions)
    : IQuery<KpiValueResponse>;

public sealed class GetKpiValueQueryValidator : AbstractValidator<GetKpiValueQuery>
{
    public GetKpiValueQueryValidator()
    {
        RuleFor(x => x.KpiId).NotEmpty().MaximumLength(8);
        RuleFor(x => x.Period).NotEmpty().MaximumLength(32);
    }
}

public sealed class GetKpiValueQueryHandler
    : IRequestHandler<GetKpiValueQuery, Result<KpiValueResponse>>
{
    private readonly IKpiValueRepository _values;

    public GetKpiValueQueryHandler(IKpiValueRepository values)
    {
        _values = values;
    }

    public async Task<Result<KpiValueResponse>> Handle(GetKpiValueQuery query,
        CancellationToken ct)
    {
        var value = await _values.GetByKeyAsync(query.KpiId, query.Period,
            query.Dimensions, ct);
        if (value is null)
        {
            return Result<KpiValueResponse>.Failure(
                Errors.NotFound($"KPI value {query.KpiId} for period {query.Period}"));
        }

        return Result<KpiValueResponse>.Success(KpiValueResponse.From(value));
    }
}
