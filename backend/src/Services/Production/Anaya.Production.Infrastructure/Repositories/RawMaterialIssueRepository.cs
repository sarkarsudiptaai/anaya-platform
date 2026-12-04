using Anaya.Production.Application.Repositories;
using Anaya.Production.Domain;

namespace Anaya.Production.Infrastructure.Repositories;

/// <summary>Aggregate repository for RawMaterialIssues.</summary>
public sealed class RawMaterialIssueRepository : EfRepository<RawMaterialIssue>, IRawMaterialIssueRepository
{
    public RawMaterialIssueRepository(ProductionDbContext db)
        : base(db)
    {
    }
}
