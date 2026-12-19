using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;

namespace Anaya.Pos.Infrastructure.Repositories;

/// <summary>Append-only audit log repository (S-E2.2).</summary>
public sealed class PosAuditLogRepository : EfRepository<PosAuditLog>, IPosAuditLogRepository
{
    public PosAuditLogRepository(PosDbContext db) : base(db)
    {
    }
}
