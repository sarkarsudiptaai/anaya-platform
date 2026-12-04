using Anaya.Returns.Application.Repositories;
using Anaya.Returns.Domain;

namespace Anaya.Returns.Infrastructure.Repositories;

/// <summary>Aggregate repository for Refunds.</summary>
public sealed class RefundRepository : EfRepository<Refund>, IRefundRepository
{
    public RefundRepository(ReturnsDbContext db)
        : base(db)
    {
    }
}
