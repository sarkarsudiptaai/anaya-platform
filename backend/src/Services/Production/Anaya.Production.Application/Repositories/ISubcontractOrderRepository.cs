using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// Subcontract-order repository. Orders are listed by subcontractor id or work
/// order id; a subcontractor with live orders cannot be deleted (checked in
/// the delete handler).
/// </summary>
public interface ISubcontractOrderRepository : IRepository<SubcontractOrder>
{
}
