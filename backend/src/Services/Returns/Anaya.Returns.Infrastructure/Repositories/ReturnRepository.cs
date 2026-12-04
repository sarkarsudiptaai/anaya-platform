using Anaya.Returns.Application.Repositories;
using Anaya.Returns.Domain;

namespace Anaya.Returns.Infrastructure.Repositories;

/// <summary>Aggregate repository for Returns.</summary>
public sealed class ReturnRepository : EfRepository<Return>, IReturnRepository
{
    public ReturnRepository(ReturnsDbContext db)
        : base(db)
    {
    }
}
