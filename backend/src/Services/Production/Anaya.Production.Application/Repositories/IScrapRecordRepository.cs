using Anaya.Production.Domain;

namespace Anaya.Production.Application.Repositories;

/// <summary>
/// Scrap-record repository. Scrap records are listed by work order id.
/// </summary>
public interface IScrapRecordRepository : IRepository<ScrapRecord>
{
}
