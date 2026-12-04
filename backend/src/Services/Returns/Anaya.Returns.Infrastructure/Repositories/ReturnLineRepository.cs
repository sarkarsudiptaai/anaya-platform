using Anaya.Returns.Application.Repositories;
using Anaya.Returns.Domain;

namespace Anaya.Returns.Infrastructure.Repositories;

/// <summary>Aggregate repository for ReturnLines.</summary>
public sealed class ReturnLineRepository : EfRepository<ReturnLine>, IReturnLineRepository
{
    public ReturnLineRepository(ReturnsDbContext db)
        : base(db)
    {
    }
}
