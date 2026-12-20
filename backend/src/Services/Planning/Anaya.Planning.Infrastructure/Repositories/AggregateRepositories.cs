using Anaya.Planning.Application.Repositories;
using Anaya.Planning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Planning.Infrastructure.Repositories;

/// <summary>Aggregate repository for Plans.</summary>
public sealed class PlanRepository : EfRepository<Plan>, IPlanRepository
{
    public PlanRepository(PlanningDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for Forecasts.</summary>
public sealed class ForecastRepository : EfRepository<Forecast>, IForecastRepository
{
    public ForecastRepository(PlanningDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for ForecastEvaluations.</summary>
public sealed class ForecastEvaluationRepository : EfRepository<ForecastEvaluation>, IForecastEvaluationRepository
{
    public ForecastEvaluationRepository(PlanningDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for ReplenishmentSuggestions.</summary>
public sealed class ReplenishmentSuggestionRepository : EfRepository<ReplenishmentSuggestion>, IReplenishmentSuggestionRepository
{
    public ReplenishmentSuggestionRepository(PlanningDbContext db)
        : base(db)
    {
    }
}

public sealed class ReplenishmentParameterRepository : EfRepository<ReplenishmentParameter>, IReplenishmentParameterRepository
{
    public ReplenishmentParameterRepository(PlanningDbContext db) : base(db) { }
}
/// <summary>Aggregate repository for OtbBudgets.</summary>
public sealed class OtbBudgetRepository : EfRepository<OtbBudget>, IOtbBudgetRepository
{
    public OtbBudgetRepository(PlanningDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for Assortments.</summary>
public sealed class AssortmentRepository : EfRepository<Assortment>, IAssortmentRepository
{
    public AssortmentRepository(PlanningDbContext db)
        : base(db)
    {
    }
}
