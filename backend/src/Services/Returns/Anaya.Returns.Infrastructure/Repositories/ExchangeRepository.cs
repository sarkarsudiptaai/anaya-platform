using Anaya.Returns.Application.Repositories;
using Anaya.Returns.Domain;

namespace Anaya.Returns.Infrastructure.Repositories;

/// <summary>Aggregate repository for Exchanges.</summary>
public sealed class ExchangeRepository : EfRepository<Exchange>, IExchangeRepository
{
    public ExchangeRepository(ReturnsDbContext db)
        : base(db)
    {
    }
}
