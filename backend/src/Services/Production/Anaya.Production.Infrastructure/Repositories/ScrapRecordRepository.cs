using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for ScrapRecords.</summary>
public sealed class ScrapRecordRepository : EfRepository<ScrapRecord>, IScrapRecordRepository
{
    public ScrapRecordRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
