using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Aggregate repository for Voids.</summary>
public sealed class VoidRepository : EfRepository<Domain.Void>, IVoidRepository
{
    public VoidRepository(PosDbContext db)
        : base(db)
    {
    }
}
