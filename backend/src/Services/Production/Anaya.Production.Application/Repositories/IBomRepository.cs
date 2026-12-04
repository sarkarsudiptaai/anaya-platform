using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// BOM repository. The (tenant, FG SKU, version) uniqueness is checked with
/// <c>ExistsAsync</c>; only one ACTIVE BOM per FG SKU is enforced in the
/// Activate handler (no extra lookup method — Infrastructure repositories are
/// thin pass-throughs over the base interface).
/// </summary>
public interface IBomRepository : IRepository<Bom>
{
}
