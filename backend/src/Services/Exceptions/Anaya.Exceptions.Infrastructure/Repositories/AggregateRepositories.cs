using Anaya.Exceptions.Application.Repositories;
using Anaya.Exceptions.Domain;

namespace Anaya.Exceptions.Infrastructure.Repositories;

/// <summary>Aggregate repository for AnomalyEvents.</summary>
public sealed class AnomalyEventRepository : EfRepository<AnomalyEvent>, IAnomalyEventRepository
{
    public AnomalyEventRepository(ExceptionsDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for ExceptionCases.</summary>
public sealed class ExceptionCaseRepository : EfRepository<ExceptionCase>, IExceptionCaseRepository
{
    public ExceptionCaseRepository(ExceptionsDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for CaseNotes.</summary>
public sealed class CaseNoteRepository : EfRepository<CaseNote>, ICaseNoteRepository
{
    public CaseNoteRepository(ExceptionsDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for AiRecommendations.</summary>
public sealed class AiRecommendationRepository : EfRepository<AiRecommendation>, IAiRecommendationRepository
{
    public AiRecommendationRepository(ExceptionsDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for AiApprovals.</summary>
public sealed class AiApprovalRepository : EfRepository<AiApproval>, IAiApprovalRepository
{
    public AiApprovalRepository(ExceptionsDbContext db)
        : base(db)
    {
    }
}

/// <summary>Aggregate repository for AuditEvents.</summary>
public sealed class AuditEventRepository : EfRepository<AuditEvent>, IAuditEventRepository
{
    public AuditEventRepository(ExceptionsDbContext db)
        : base(db)
    {
    }
}
