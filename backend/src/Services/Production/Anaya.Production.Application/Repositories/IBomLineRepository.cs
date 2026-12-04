using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// BOM-line repository. Duplicate raw SKUs on one BOM are checked with
/// <c>ExistsAsync</c>; lines are listed by BOM id.
/// </summary>
public interface IBomLineRepository : IRepository<BomLine>
{
}
