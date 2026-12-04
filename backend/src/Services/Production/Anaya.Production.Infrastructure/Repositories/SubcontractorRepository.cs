using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for Subcontractors.</summary>
public sealed class SubcontractorRepository : EfRepository<Subcontractor>, ISubcontractorRepository
{
    public SubcontractorRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
