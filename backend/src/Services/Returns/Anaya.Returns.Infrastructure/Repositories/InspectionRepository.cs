using Anaya.Returns.Application.Repositories;
using Anaya.Returns.Domain;

namespace Anaya.Returns.Infrastructure.Repositories;

/// <summary>Aggregate repository for Inspections.</summary>
public sealed class InspectionRepository : EfRepository<Inspection>, IInspectionRepository
{
    public InspectionRepository(ReturnsDbContext db)
        : base(db)
    {
    }
}
