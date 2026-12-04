using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for QcInspections.</summary>
public sealed class QcInspectionRepository : EfRepository<QcInspection>, IQcInspectionRepository
{
    public QcInspectionRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
