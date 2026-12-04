using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Application.Repositories;

/// <summary>Three-way-match repository. Matches for an invoice are read with <c>ListAsync</c> on InvoiceId.</summary>
public interface IThreeWayMatchRepository : IRepository<ThreeWayMatch>
{
}
