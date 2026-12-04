using Anaya.Procurement.Application.Repositories;
using Anaya.Procurement.Domain;

namespace Anaya.Procurement.Infrastructure.Repositories;

/// <summary>Aggregate repository for ThreeWayMatchs.</summary>
public sealed class ThreeWayMatchRepository : EfRepository<ThreeWayMatch>, IThreeWayMatchRepository
{
    public ThreeWayMatchRepository(ProcurementDbContext db)
        : base(db)
    {
    }
}
