using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// QC-inspection repository. The receipt handler finds the PASS inspection for
/// a work order with <c>ListAsync</c> on (reference type, reference id, result).
/// </summary>
public interface IQcInspectionRepository : IRepository<QcInspection>
{
}
