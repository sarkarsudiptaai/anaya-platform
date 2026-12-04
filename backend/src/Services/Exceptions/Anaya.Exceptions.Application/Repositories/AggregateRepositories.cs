using Anaya.Exceptions.Domain;

namespace Anaya.Exceptions.Application.Repositories;

public interface IAnomalyEventRepository : IRepository<AnomalyEvent>
{
}

public interface IExceptionCaseRepository : IRepository<ExceptionCase>
{
}

public interface ICaseNoteRepository : IRepository<CaseNote>
{
}

public interface IAiRecommendationRepository : IRepository<AiRecommendation>
{
}

public interface IAiApprovalRepository : IRepository<AiApproval>
{
}

public interface IAuditEventRepository : IRepository<AuditEvent>
{
}
