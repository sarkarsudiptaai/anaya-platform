using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// Work-centre repository. Code uniqueness per tenant is checked with
/// <c>ExistsAsync</c>. No table references work centres yet, so deletes are
/// unguarded.
/// </summary>
public interface IWorkCentreRepository : IRepository<WorkCentre>
{
}
