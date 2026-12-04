using Anaya.Exceptions.Application;
using Anaya.Exceptions.Application.Commands.AiRecommendations;
using Anaya.Exceptions.Application.Commands.AnomalyEvents;
using Anaya.Exceptions.Application.Commands.AuditEvents;
using Anaya.Exceptions.Application.Commands.CaseNotes;
using Anaya.Exceptions.Application.Commands.ExceptionCases;
using Anaya.Exceptions.Domain;
using Anaya.Exceptions.Infrastructure;
using Anaya.Exceptions.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Exceptions.Tests;

/// <summary>
/// Database-gated tests (skipped unless EXCEPTIONS_TEST_CONNECTION is set).
/// These prove what the in-memory handler tests cannot: the real EF
/// repositories round-trip through PostgreSQL, the DDL unique constraint
/// (case number per tenant) is enforced by the database, the tenant query
/// filter hides other tenants' rows, the two in-service FKs
/// (case_notes.case_id → exception_cases.id and
/// ai_approvals.recommendation_id → ai_recommendations.id, both Restrict)
/// are enforced by the database, and the real <c>EfInboxStore</c> records
/// an event id exactly once — the second recording returns false.
///
/// The schema is sql/15_exceptions.sql (8 tables, schema "exceptions"),
/// run by Babi — never by EF migrations. These tests assume it is already
/// applied to the database EXCEPTIONS_TEST_CONNECTION points at.
/// </summary>
public sealed class ExceptionsDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    public ExceptionsDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    [RequiresPostgres]
    public async Task Anomaly_RoundTrips_ThroughRealRepositories_TenantStamped()
    {
        Guid anomalyId;
        var entityId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new CreateAnomalyEventCommandHandler(
                new AnomalyEventRepository(db), db,
                new OutboxWriter(db, tenant), tenant);

            var result = await handler.Handle(
                new CreateAnomalyEventCommand(new CreateAnomalyEventRequest(
                    "A01", "POS_SALE", entityId, "HIGH", "{\"saleId\":\"S-1\"}")),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            anomalyId = result.Value!.Id;
        }

        // A fresh context re-reads from the database: the row exists, the
        // tenant was stamped by SaveChangesAsync, and the outbox row is
        // PENDING with the real aggregate id.
        using (var db = _fixture.CreateDbContext())
        {
            var anomaly = await db.AnomalyEvents.FirstOrDefaultAsync(a => a.Id == anomalyId);
            anomaly.Should().NotBeNull();
            anomaly!.TenantId.Should().Be(_fixture.TenantId);
            anomaly.RuleCode.Should().Be("A01");
            anomaly.EntityType.Should().Be("POS_SALE");
            anomaly.EntityId.Should().Be(entityId);
            anomaly.Severity.Should().Be("HIGH");
            anomaly.Status.Should().Be(AnomalyEvent.Open);
            anomaly.Version.Should().Be(1);

            var outbox = await db.OutboxEvents
                .Where(e => e.AggregateId == anomalyId)
                .ToListAsync();
            outbox.Should().ContainSingle();
            outbox[0].EventType.Should().Be(nameof(Anaya.Shared.Contracts.AnomalyDetected));
            outbox[0].Status.Should().Be("PENDING");
            outbox[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task FullFlow_RoundTrips_Anomaly_Case_Note_Recommendation_Approve_Execute_Audit()
    {
        Guid anomalyId;
        Guid caseId;
        Guid noteId;
        Guid recommendationId;
        Guid auditId;
        var entityId = Guid.NewGuid();
        var approver = Guid.NewGuid();
        var author = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var anomalies = new AnomalyEventRepository(db);
            var cases = new ExceptionCaseRepository(db);
            var notes = new CaseNoteRepository(db);
            var recommendations = new AiRecommendationRepository(db);
            var approvals = new AiApprovalRepository(db);
            var auditEvents = new AuditEventRepository(db);

            var anomaly = await new CreateAnomalyEventCommandHandler(anomalies, db, outbox, tenant)
                .Handle(new CreateAnomalyEventCommand(new CreateAnomalyEventRequest(
                    "A03", "POS_SALE", entityId, "HIGH", "{\"saleId\":\"S-1\"}")),
                    CancellationToken.None);
            anomaly.IsSuccess.Should().BeTrue();
            anomalyId = anomaly.Value!.Id;

            var investigated = await new StartInvestigationAnomalyEventCommandHandler(anomalies, db)
                .Handle(new StartInvestigationAnomalyEventCommand(anomalyId), CancellationToken.None);
            investigated.IsSuccess.Should().BeTrue();
            investigated.Value!.Status.Should().Be(AnomalyEvent.Investigating);

            var resolved = await new ResolveAnomalyEventCommandHandler(anomalies, db, outbox, tenant)
                .Handle(new ResolveAnomalyEventCommand(anomalyId), CancellationToken.None);
            resolved.IsSuccess.Should().BeTrue();
            resolved.Value!.Status.Should().Be(AnomalyEvent.Resolved);

            var exceptionCase = await new CreateExceptionCaseCommandHandler(cases, db, outbox, tenant)
                .Handle(new CreateExceptionCaseCommand(new CreateExceptionCaseRequest(
                    "CASE-" + Guid.NewGuid().ToString("N")[..8], "ANOMALY", anomalyId,
                    "Refund fraud suspected", author)),
                    CancellationToken.None);
            exceptionCase.IsSuccess.Should().BeTrue();
            caseId = exceptionCase.Value!.Id;

            var assigned = await new AssignExceptionCaseCommandHandler(cases, db, outbox, tenant)
                .Handle(new AssignExceptionCaseCommand(caseId,
                    new AssignExceptionCaseRequest(author)), CancellationToken.None);
            assigned.IsSuccess.Should().BeTrue();
            assigned.Value!.AssignedTo.Should().Be(author);

            var note = await new AddCaseNoteCommandHandler(cases, notes, db, outbox, tenant)
                .Handle(new AddCaseNoteCommand(new AddCaseNoteRequest(
                    caseId, author, "Checked the till tape.")),
                    CancellationToken.None);
            note.IsSuccess.Should().BeTrue();
            noteId = note.Value!.Id;

            var recommendation = await new CreateAiRecommendationCommandHandler(
                    recommendations, db, outbox, tenant)
                .Handle(new CreateAiRecommendationCommand(new CreateAiRecommendationRequest(
                    "PRICE", entityId, "{\"sku\":\"X\",\"price\":95}", 87.5m)),
                    CancellationToken.None);
            recommendation.IsSuccess.Should().BeTrue();
            recommendationId = recommendation.Value!.Id;

            var approved = await new ApproveAiRecommendationCommandHandler(
                    recommendations, approvals, db, outbox, tenant)
                .Handle(new ApproveAiRecommendationCommand(recommendationId, approver, "Margin checked."),
                    CancellationToken.None);
            approved.IsSuccess.Should().BeTrue();
            approved.Value!.Status.Should().Be(AiRecommendation.Approved);

            var executed = await new MarkExecutedAiRecommendationCommandHandler(
                    recommendations, db, outbox, tenant)
                .Handle(new MarkExecutedAiRecommendationCommand(recommendationId),
                    CancellationToken.None);
            executed.IsSuccess.Should().BeTrue();
            executed.Value!.Status.Should().Be(AiRecommendation.Executed);

            var audit = await new RecordAuditEventCommandHandler(auditEvents, db)
                .Handle(new RecordAuditEventCommand(new RecordAuditEventRequest(
                    approver, "CASE_CLOSED", "ExceptionCase", caseId, null, null)),
                    CancellationToken.None);
            audit.IsSuccess.Should().BeTrue();
            auditId = audit.Value!.Id;
        }

        // A fresh context re-reads the whole flow from the database.
        using (var db = _fixture.CreateDbContext())
        {
            var anomaly = await db.AnomalyEvents.FirstOrDefaultAsync(a => a.Id == anomalyId);
            anomaly!.Status.Should().Be(AnomalyEvent.Resolved);

            var exceptionCase = await db.ExceptionCases.FirstOrDefaultAsync(c => c.Id == caseId);
            exceptionCase!.Status.Should().Be(ExceptionCase.Open);
            exceptionCase.AssignedTo.Should().Be(author);

            var note = await db.CaseNotes.FirstOrDefaultAsync(n => n.Id == noteId);
            note!.Note.Should().Be("Checked the till tape.");

            var recommendation = await db.AiRecommendations.FirstOrDefaultAsync(r => r.Id == recommendationId);
            recommendation!.Status.Should().Be(AiRecommendation.Executed);

            var approval = await db.AiApprovals.FirstOrDefaultAsync(a => a.RecommendationId == recommendationId);
            approval.Should().NotBeNull();
            approval!.Approver.Should().Be(approver);
            approval.Decision.Should().Be(AiApproval.Approved);

            var audit = await db.AuditEvents.FirstOrDefaultAsync(a => a.Id == auditId);
            audit!.Action.Should().Be("CASE_CLOSED");

            var outbox = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .Select(e => e.EventType)
                .ToListAsync();
            outbox.Should().Contain("AnomalyDetected");
            outbox.Should().Contain("AnomalyResolved");
            outbox.Should().Contain("ExceptionCaseOpened");
            outbox.Should().Contain("ExceptionCaseAssigned");
            outbox.Should().Contain("CaseNoteAdded");
            outbox.Should().Contain("AiRecommendationMade");
            outbox.Should().Contain("AiRecommendationApproved");
            outbox.Should().Contain("AiRecommendationExecuted");
            outbox.Should().NotContain("AnomalyDismissed");
        }
    }

    [RequiresPostgres]
    public async Task UniqueConstraint_EnforcedByDatabase_CaseNumberPerTenant()
    {
        var caseNumber = "CASE-" + Guid.NewGuid().ToString("N")[..8];

        using (var db = _fixture.CreateDbContext())
        {
            var exceptionCase = ExceptionCase.Create(
                caseNumber, "ANOMALY", Guid.NewGuid(), "Title", null).Value!;
            db.ExceptionCases.Add(exceptionCase);
            await db.SaveChangesAsync();

            var duplicate = ExceptionCase.Create(
                caseNumber, "FAILURE", Guid.NewGuid(), "Other title", null).Value!;
            db.ExceptionCases.Add(duplicate);
            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
            db.Entry(duplicate).State = EntityState.Detached;
        }
    }

    [RequiresPostgres]
    public async Task TenantFilter_HidesOtherTenantsRows()
    {
        var otherTenantId = Guid.NewGuid();
        Guid otherAnomalyId;

        using (var otherDb = _fixture.CreateDbContext(otherTenantId))
        {
            var tenant = new FixedTenantProvider(otherTenantId);
            var handler = new CreateAnomalyEventCommandHandler(
                new AnomalyEventRepository(otherDb), otherDb,
                new OutboxWriter(otherDb, tenant), tenant);

            var result = await handler.Handle(
                new CreateAnomalyEventCommand(new CreateAnomalyEventRequest(
                    "A01", "POS_SALE", Guid.NewGuid(), null, null)),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            otherAnomalyId = result.Value!.Id;
        }

        try
        {
            using (var db = _fixture.CreateDbContext())
            {
                var anomaly = await db.AnomalyEvents.FirstOrDefaultAsync(a => a.Id == otherAnomalyId);
                anomaly.Should().BeNull();

                var list = await db.AnomalyEvents.ToListAsync();
                list.Should().NotContain(a => a.Id == otherAnomalyId);
            }
        }
        finally
        {
            // The fixture only cleans the fixture tenant — remove the
            // other tenant's row directly.
            using (var otherDb = _fixture.CreateDbContext(otherTenantId))
            {
                var anomaly = await otherDb.AnomalyEvents.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(a => a.Id == otherAnomalyId);
                if (anomaly is not null)
                {
                    otherDb.AnomalyEvents.Remove(anomaly);
                    await otherDb.SaveChangesAsync();
                }
            }
        }
    }

    [RequiresPostgres]
    public async Task ForeignKeys_Enforced_Restrict_NoteAndApproval()
    {
        Guid caseId;
        Guid recommendationId;

        using (var db = _fixture.CreateDbContext())
        {
            var exceptionCase = ExceptionCase.Create(
                "CASE-" + Guid.NewGuid().ToString("N")[..8],
                "ANOMALY", Guid.NewGuid(), "Title", null).Value!;
            db.ExceptionCases.Add(exceptionCase);
            await db.SaveChangesAsync();
            caseId = exceptionCase.Id;

            var note = CaseNote.Create(caseId, Guid.NewGuid(), "A note.").Value!;
            db.CaseNotes.Add(note);
            await db.SaveChangesAsync();

            db.ExceptionCases.Remove(exceptionCase);
            var act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
            db.Entry(exceptionCase).State = EntityState.Unchanged;

            var recommendation = AiRecommendation.Create(
                "PRICE", Guid.NewGuid(), "{}", null).Value!;
            db.AiRecommendations.Add(recommendation);
            await db.SaveChangesAsync();
            recommendationId = recommendation.Id;

            var approval = AiApproval.Create(
                recommendationId, Guid.NewGuid(), AiApproval.Approved, null).Value!;
            db.AiApprovals.Add(approval);
            await db.SaveChangesAsync();

            db.AiRecommendations.Remove(recommendation);
            var act2 = async () => await db.SaveChangesAsync();
            await act2.Should().ThrowAsync<DbUpdateException>();
        }

        // Both parents still exist — the deletes were refused.
        using (var db = _fixture.CreateDbContext())
        {
            var exceptionCase = await db.ExceptionCases.FirstOrDefaultAsync(c => c.Id == caseId);
            exceptionCase.Should().NotBeNull();

            var recommendation = await db.AiRecommendations.FirstOrDefaultAsync(r => r.Id == recommendationId);
            recommendation.Should().NotBeNull();
        }
    }

    [RequiresPostgres]
    public async Task EfInboxStore_RecordsExactlyOnce()
    {
        var eventId = "ExceptionsTest:" + Guid.NewGuid().ToString("N");

        using (var db = _fixture.CreateDbContext())
        {
            var inbox = new EfInboxStore(db);

            var first = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            first.Should().BeTrue();
            await db.SaveChangesAsync();

            var second = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            second.Should().BeFalse();
            await db.SaveChangesAsync();
        }
    }
}
