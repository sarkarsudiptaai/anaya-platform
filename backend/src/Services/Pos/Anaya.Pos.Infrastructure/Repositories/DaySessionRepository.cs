using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Aggregate repository for DaySessions.</summary>
public sealed class DaySessionRepository : EfRepository<DaySession>, IDaySessionRepository
{
    public DaySessionRepository(PosDbContext db)
        : base(db)
    {
    }
}
