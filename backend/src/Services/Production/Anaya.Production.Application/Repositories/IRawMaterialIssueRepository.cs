using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// Raw-material-issue repository. Cumulative issued quantities per (work order,
/// raw SKU) are summed from <c>ListAsync</c> — no extra lookup method.
/// </summary>
public interface IRawMaterialIssueRepository : IRepository<RawMaterialIssue>
{
}
