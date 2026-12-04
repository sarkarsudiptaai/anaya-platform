using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for WorkCentres.</summary>
public sealed class WorkCentreRepository : EfRepository<WorkCentre>, IWorkCentreRepository
{
    public WorkCentreRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
