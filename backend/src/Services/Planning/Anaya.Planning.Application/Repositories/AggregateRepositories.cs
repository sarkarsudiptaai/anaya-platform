using Anaya.Planning.Domain;

namespace Anaya.Planning.Application.Repositories;

public interface IPlanRepository : IRepository<Plan>
{
}

public interface IForecastRepository : IRepository<Forecast>
{
}

public interface IForecastEvaluationRepository : IRepository<ForecastEvaluation>
{
}

public interface IReplenishmentSuggestionRepository : IRepository<ReplenishmentSuggestion>
{
}

public interface IOtbBudgetRepository : IRepository<OtbBudget>
{
}

public interface IAssortmentRepository : IRepository<Assortment>
{
}

public interface IReplenishmentParameterRepository : IRepository<ReplenishmentParameter> { }
