using Anaya.Shared.Kernel;

namespace Anaya.Planning.Domain;

/// <summary>
/// Accuracy of one forecast, per D8 K47: WAPE = SUM(|actual − forecast|)
/// / SUM(actual) × 100; Bias = SUM(forecast − actual) / SUM(actual) × 100.
/// Never MAPE alone on near-zero sellers. The DDL stores the two measures
/// as given — the caller computes them (the aggregate sums live outside
/// this row, so no computation is invented here) and this service records
/// the result. WAPE is a percentage of absolute error, so it is never
/// negative; Bias is signed. An evaluation is a measured fact: it is
/// never edited or deleted.
/// </summary>
public sealed class ForecastEvaluation : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid ForecastId { get; private set; }
    public decimal Wape { get; private set; }
    public decimal Bias { get; private set; }
    public DateTimeOffset EvaluatedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ForecastEvaluation()
    {
    }

    private ForecastEvaluation(Guid forecastId, decimal wape, decimal bias)
    {
        Id = Guid.NewGuid();
        ForecastId = forecastId;
        Wape = wape;
        Bias = bias;
        EvaluatedAt = DateTimeOffset.UtcNow;
    }

    public static Result<ForecastEvaluation> Create(Guid forecastId, decimal wape,
        decimal bias)
    {
        if (forecastId == Guid.Empty)
        {
            return Result<ForecastEvaluation>.Failure(Errors.Validation(
                "ForecastId is required."));
        }

        // K47: WAPE is built from absolute errors, so it is never negative.
        if (wape < 0)
        {
            return Result<ForecastEvaluation>.Failure(Errors.Validation(
                "Wape cannot be negative."));
        }

        return Result<ForecastEvaluation>.Success(
            new ForecastEvaluation(forecastId, wape, bias));
    }
}
