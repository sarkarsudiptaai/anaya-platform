using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// Subcontractor repository. The (tenant, supplier) uniqueness is checked with
/// <c>ExistsAsync</c>.
/// </summary>
public interface ISubcontractorRepository : IRepository<Subcontractor>
{
}
