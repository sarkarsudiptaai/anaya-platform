using Anaya.Catalog.Domain;

namespace Anaya.Catalog.Application.Repositories;

/// <summary>HSN master repository. HSN code is globally unique (not per tenant);
/// uniqueness is checked with <c>ExistsAsync</c> and enforced by the DDL.</summary>
public interface IHsnMasterRepository : IRepository<HsnMaster>
{
}
