using System.Linq.Expressions;
using Anaya.Exceptions.Application;
using Anaya.Exceptions.Application.Commands.AiRecommendations;
using Anaya.Exceptions.Application.Commands.AnomalyEvents;
using Anaya.Exceptions.Application.Commands.AuditEvents;
using Anaya.Exceptions.Application.Commands.CaseNotes;
using Anaya.Exceptions.Application.Commands.ExceptionCases;
using Anaya.Exceptions.Application.Queries.AiApprovals;
using Anaya.Exceptions.Application.Queries.AiRecommendations;
using Anaya.Exceptions.Application.Queries.AnomalyEvents;
using Anaya.Exceptions.Application.Queries.AuditEvents;
using Anaya.Exceptions.Application.Queries.CaseNotes;
using Anaya.Exceptions.Application.Queries.ExceptionCases;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Exceptions.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Exceptions.Tests;

/// <summary>
/// Handler tests for the Exceptions service, against hand-written in-memory
/// fake repositories — no Moq, no database. The ValidationBehavior pipeline
/// is NOT exercised here (see ValidatorTests); these tests prove handler
/// logic: the anomaly lifecycle (OPEN → INVESTIGATING → RESOLVED, or
/// OPEN/INVESTIGATING → DISMISSED; an anomaly once raised is never
/// edited, only moved), the case lifecycle (OPEN → INVESTIGATING →
/// RESOLVED → CLOSED; only the title is editable, and only while the case
/// is being worked; closing records ClosedAt and is terminal; only an OPEN
/// case is ever deleted; the case number is unique per tenant, 409 on a
/// duplicate), the case note (append-only, never edited, never deleted; a
/// CLOSED case takes no more notes), the AI recommendation lifecycle
/// (PENDING → APPROVED → EXECUTED, or PENDING → REJECTED; a person's
/// approval or rejection is written as an AiApproval row in the same unit
/// of work as the status change, so the decision and the recommendation
/// can never disagree; approval never applies anything; only an APPROVED
/// recommendation can be marked EXECUTED), the audit event (append-only,
/// RQ-53; no outbox event — an audit event IS the record), and that every
/// outbox write forwards the entity's real id (the Catalog v1 Guid.Empty
/// bug must not recur).
///
/// VERIFIED handler surface (read from Anaya.Exceptions.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets):
///   Commands (17): Create/StartInvestigation/Resolve/DismissAnomalyEvent,
///     Create/Update/Assign/StartInvestigation/Resolve/Close/
///     DeleteExceptionCase, AddCaseNote, Create/Approve/Reject/
///     MarkExecutedAiRecommendation, RecordAuditEvent.
///   Queries (12): Get/List for all six aggregates, with the filters the
///     controllers pass (anomalies by rule code / entity type/id /
///     severity / status; cases by source type/id / status / assignee;
///     notes by case; recommendations by type / entity id / status;
///     approvals by recommendation / approver / decision; audit events by
///     actor / action / entity type/id).
///   Consumers (0): Exceptions publishes only — anomalies arrive through
///     this API from whatever detector raises them, not by inbound events
///     (a consumer would need the detection rule itself, and the DDL
///     carries no rule definitions). IInboxStore exists only because
///     Infrastructure's EfInboxStore implements it (the Warehouse lesson);
///     the DB tests still prove it records exactly once.
///   Outbox events (12, Shared.Contracts): AnomalyDetected /
///     AnomalyResolved / AnomalyDismissed (aggregate "AnomalyEvent"),
///     ExceptionCaseOpened / ExceptionCaseAssigned /
///     ExceptionCaseResolved / ExceptionCaseClosed (aggregate
///     "ExceptionCase"), CaseNoteAdded (aggregate "CaseNote"),
///     AiRecommendationMade / AiRecommendationApproved /
///     AiRecommendationRejected / AiRecommendationExecuted (aggregate
///     "AiRecommendation"). No event on starting an investigation (a
///     working state, not a business event), none on any update or delete,
///     and none for audit rows — those are bookkeeping or the record
///     itself, not cross-service facts.
///   No idempotency keys anywhere in this service: no create carries one,
///     so there is no replay path and no IsReplay fact (unlike Finance's
///     CreateJournalEntry). A second case with the same case number is a
///     409, not a replay (with a 23505 race fallback in the handler — the
///     fallback cannot be exercised by the in-memory fakes, which never
///     throw DbUpdateException, so it is not asserted here).
///   One in-memory-only caveat, documented where it bites: the fake unit
///     of work has no transaction, so a handler that mutates entities and
///     then fails leaves the mutations in memory. No Exceptions handler
///     mutates before its failure check, so no test asserts entity state
///     after a failed command — it asserts the failure result instead.
///     A second in-memory difference, handled by the fakes (see
///     <see cref="InMemoryRepository{T}"/>): EF Core queries do not see
///     entities added but not yet saved. The fake therefore stages added
///     entities until SaveChangesAsync, exactly like EF.
/// </summary>
public sealed class HandlerTests
{
    // ------------------------------------------------------------------
    // Anomaly events.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateAnomalyEvent_Succeeds_EmitsAnomalyDetected_WithRealId()
    {
        var world = new World();
        var entityId = Guid.NewGuid();

        var result = await world.CreateAnomalyEventHandler().Handle(
            new CreateAnomalyEventCommand(new CreateAnomalyEventRequest(
                "A01", "POS_SALE", entityId, "HIGH", "{\"saleId\":\"S-1\"}")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.RuleCode.Should().Be("A01");
        result.Value.EntityType.Should().Be("POS_SALE");
        result.Value.EntityId.Should().Be(entityId);
        result.Value.Severity.Should().Be("HIGH");
        result.Value.Status.Should().Be(AnomalyEvent.Open);
        world.Anomalies.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("AnomalyEvent");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(AnomalyDetected));
        var evt = (AnomalyDetected)payload;
        evt.AnomalyEventId.Should().Be(result.Value.Id);
        evt.RuleCode.Should().Be("A01");
        evt.Severity.Should().Be("HIGH");
    }

    [Fact]
    public async Task CreateAnomalyEvent_DefaultsSeverityAndPayload_WhenOmitted()
    {
        var world = new World();

        var result = await world.CreateAnomalyEventHandler().Handle(
            new CreateAnomalyEventCommand(new CreateAnomalyEventRequest(
                "A03", "POS_SALE", Guid.NewGuid(), null, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Severity.Should().Be(AnomalyEvent.Medium);
        result.Value.Payload.Should().Be("{}");
    }

    [Fact]
    public async Task CreateAnomalyEvent_InvalidRuleCode_Fails()
    {
        var world = new World();

        var result = await world.CreateAnomalyEventHandler().Handle(
            new CreateAnomalyEventCommand(new CreateAnomalyEventRequest(
                "", "POS_SALE", Guid.NewGuid(), null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Anomalies.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task StartInvestigationAnomalyEvent_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var anomaly = world.SeedAnomaly("A01", "POS_SALE");

        var result = await world.StartInvestigationAnomalyEventHandler().Handle(
            new StartInvestigationAnomalyEventCommand(anomaly.Id),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(AnomalyEvent.Investigating);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task StartInvestigationAnomalyEvent_WrongState_Fails()
    {
        var world = new World();
        var anomaly = world.SeedAnomaly("A01", "POS_SALE");
        anomaly.StartInvestigation();

        var result = await world.StartInvestigationAnomalyEventHandler().Handle(
            new StartInvestigationAnomalyEventCommand(anomaly.Id),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task StartInvestigationAnomalyEvent_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.StartInvestigationAnomalyEventHandler().Handle(
            new StartInvestigationAnomalyEventCommand(Guid.NewGuid()),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ResolveAnomalyEvent_FromOpen_Succeeds_EmitsAnomalyResolved()
    {
        var world = new World();
        var anomaly = world.SeedAnomaly("A01", "POS_SALE");

        var result = await world.ResolveAnomalyEventHandler().Handle(
            new ResolveAnomalyEventCommand(anomaly.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(AnomalyEvent.Resolved);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("AnomalyEvent");
        aggregateId.Should().Be(anomaly.Id);
        eventType.Should().Be(nameof(AnomalyResolved));
        ((AnomalyResolved)payload).AnomalyEventId.Should().Be(anomaly.Id);
    }

    [Fact]
    public async Task ResolveAnomalyEvent_FromResolved_Fails()
    {
        var world = new World();
        var anomaly = world.SeedAnomaly("A01", "POS_SALE");
        anomaly.Resolve();

        var result = await world.ResolveAnomalyEventHandler().Handle(
            new ResolveAnomalyEventCommand(anomaly.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DismissAnomalyEvent_FromInvestigating_Succeeds_EmitsAnomalyDismissed()
    {
        var world = new World();
        var anomaly = world.SeedAnomaly("A02", "POS_SALE");
        anomaly.StartInvestigation();

        var result = await world.DismissAnomalyEventHandler().Handle(
            new DismissAnomalyEventCommand(anomaly.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(AnomalyEvent.Dismissed);
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(AnomalyDismissed));
    }

    [Fact]
    public async Task DismissAnomalyEvent_FromDismissed_Fails()
    {
        var world = new World();
        var anomaly = world.SeedAnomaly("A02", "POS_SALE");
        anomaly.Dismiss();

        var result = await world.DismissAnomalyEventHandler().Handle(
            new DismissAnomalyEventCommand(anomaly.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task GetAnomalyEventById_Succeeds()
    {
        var world = new World();
        var anomaly = world.SeedAnomaly("A01", "POS_SALE");

        var result = await world.GetAnomalyEventByIdHandler().Handle(
            new GetAnomalyEventByIdQuery(anomaly.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(anomaly.Id);
    }

    [Fact]
    public async Task GetAnomalyEventById_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetAnomalyEventByIdHandler().Handle(
            new GetAnomalyEventByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListAnomalyEvents_FiltersByRuleCodeSeverityAndStatus()
    {
        var world = new World();
        world.SeedAnomaly("A01", "POS_SALE", "HIGH");
        var dismissed = world.SeedAnomaly("A02", "POS_SALE", "LOW");
        dismissed.Dismiss();
        world.SeedAnomaly("A01", "REFUND", "HIGH");

        var byRule = await world.ListAnomalyEventsHandler().Handle(
            new ListAnomalyEventsQuery(new PaginationParams(1, 20), "A01", null, null, null, null),
            CancellationToken.None);
        byRule.IsSuccess.Should().BeTrue();
        byRule.Value!.Total.Should().Be(2);

        var bySeverity = await world.ListAnomalyEventsHandler().Handle(
            new ListAnomalyEventsQuery(new PaginationParams(1, 20), null, null, null, "LOW", null),
            CancellationToken.None);
        bySeverity.Value!.Total.Should().Be(1);

        var byStatus = await world.ListAnomalyEventsHandler().Handle(
            new ListAnomalyEventsQuery(new PaginationParams(1, 20), null, null, null, null, "DISMISSED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(dismissed.Id);
    }

    // ------------------------------------------------------------------
    // Exception cases.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateExceptionCase_Succeeds_EmitsExceptionCaseOpened_WithRealId()
    {
        var world = new World();
        var sourceId = Guid.NewGuid();

        var result = await world.CreateExceptionCaseHandler().Handle(
            new CreateExceptionCaseCommand(new CreateExceptionCaseRequest(
                "CASE-1", "ANOMALY", sourceId, "Refund fraud suspected", null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CaseNumber.Should().Be("CASE-1");
        result.Value.SourceType.Should().Be("ANOMALY");
        result.Value.SourceId.Should().Be(sourceId);
        result.Value.Status.Should().Be(ExceptionCase.Open);
        world.Cases.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("ExceptionCase");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(ExceptionCaseOpened));
        var evt = (ExceptionCaseOpened)payload;
        evt.ExceptionCaseId.Should().Be(result.Value.Id);
        evt.CaseNumber.Should().Be("CASE-1");
    }

    [Fact]
    public async Task CreateExceptionCase_DuplicateCaseNumber_ReturnsConflict()
    {
        var world = new World();
        world.SeedCase("CASE-1", "ANOMALY");

        var result = await world.CreateExceptionCaseHandler().Handle(
            new CreateExceptionCaseCommand(new CreateExceptionCaseRequest(
                "CASE-1", "ANOMALY", Guid.NewGuid(), "Another title", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Cases.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateExceptionCase_InvalidTitle_Fails()
    {
        var world = new World();

        var result = await world.CreateExceptionCaseHandler().Handle(
            new CreateExceptionCaseCommand(new CreateExceptionCaseRequest(
                "CASE-1", "ANOMALY", Guid.NewGuid(), "", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateExceptionCase_FromOpen_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");

        var result = await world.UpdateExceptionCaseHandler().Handle(
            new UpdateExceptionCaseCommand(exceptionCase.Id,
                new UpdateExceptionCaseRequest("Updated title")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Title.Should().Be("Updated title");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateExceptionCase_FromResolved_Fails()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");
        exceptionCase.Resolve();

        var result = await world.UpdateExceptionCaseHandler().Handle(
            new UpdateExceptionCaseCommand(exceptionCase.Id,
                new UpdateExceptionCaseRequest("Updated title")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task AssignExceptionCase_Succeeds_EmitsExceptionCaseAssigned()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");
        var assignee = Guid.NewGuid();

        var result = await world.AssignExceptionCaseHandler().Handle(
            new AssignExceptionCaseCommand(exceptionCase.Id,
                new AssignExceptionCaseRequest(assignee)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.AssignedTo.Should().Be(assignee);
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("ExceptionCase");
        aggregateId.Should().Be(exceptionCase.Id);
        eventType.Should().Be(nameof(ExceptionCaseAssigned));
        ((ExceptionCaseAssigned)payload).AssignedTo.Should().Be(assignee);
    }

    [Fact]
    public async Task AssignExceptionCase_FromResolved_Fails()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");
        exceptionCase.Resolve();

        var result = await world.AssignExceptionCaseHandler().Handle(
            new AssignExceptionCaseCommand(exceptionCase.Id,
                new AssignExceptionCaseRequest(Guid.NewGuid())),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task StartInvestigationExceptionCase_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");

        var result = await world.StartInvestigationExceptionCaseHandler().Handle(
            new StartInvestigationExceptionCaseCommand(exceptionCase.Id),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ExceptionCase.Investigating);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ResolveExceptionCase_FromOpen_Succeeds_EmitsExceptionCaseResolved()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");

        var result = await world.ResolveExceptionCaseHandler().Handle(
            new ResolveExceptionCaseCommand(exceptionCase.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ExceptionCase.Resolved);
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(ExceptionCaseResolved));
    }

    [Fact]
    public async Task CloseExceptionCase_FromResolved_Succeeds_EmitsExceptionCaseClosed_AndRecordsClosedAt()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");
        exceptionCase.Resolve();

        var result = await world.CloseExceptionCaseHandler().Handle(
            new CloseExceptionCaseCommand(exceptionCase.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(ExceptionCase.Closed);
        result.Value.ClosedAt.Should().NotBeNull();
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(ExceptionCaseClosed));
    }

    [Fact]
    public async Task CloseExceptionCase_FromOpen_Fails()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");

        var result = await world.CloseExceptionCaseHandler().Handle(
            new CloseExceptionCaseCommand(exceptionCase.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DeleteExceptionCase_FromOpen_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");

        var result = await world.DeleteExceptionCaseHandler().Handle(
            new DeleteExceptionCaseCommand(exceptionCase.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Cases.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteExceptionCase_FromInvestigating_ReturnsConflict()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");
        exceptionCase.StartInvestigation();

        var result = await world.DeleteExceptionCaseHandler().Handle(
            new DeleteExceptionCaseCommand(exceptionCase.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Cases.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteExceptionCase_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteExceptionCaseHandler().Handle(
            new DeleteExceptionCaseCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task GetExceptionCaseById_Succeeds()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");

        var result = await world.GetExceptionCaseByIdHandler().Handle(
            new GetExceptionCaseByIdQuery(exceptionCase.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CaseNumber.Should().Be("CASE-1");
    }

    [Fact]
    public async Task ListExceptionCases_FiltersByStatusAndAssignee()
    {
        var world = new World();
        var assignee = Guid.NewGuid();
        var assigned = world.SeedCase("CASE-1", "ANOMALY", assignee);
        var resolved = world.SeedCase("CASE-2", "FAILURE");
        resolved.Resolve();
        world.SeedCase("CASE-3", "ANOMALY");

        var byStatus = await world.ListExceptionCasesHandler().Handle(
            new ListExceptionCasesQuery(new PaginationParams(1, 20), null, null, "RESOLVED", null),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(resolved.Id);

        var byAssignee = await world.ListExceptionCasesHandler().Handle(
            new ListExceptionCasesQuery(new PaginationParams(1, 20), null, null, null, assignee),
            CancellationToken.None);
        byAssignee.Value!.Total.Should().Be(1);
        byAssignee.Value.Items[0].Id.Should().Be(assigned.Id);
    }

    // ------------------------------------------------------------------
    // Case notes.
    // ------------------------------------------------------------------

    [Fact]
    public async Task AddCaseNote_Succeeds_EmitsCaseNoteAdded_WithRealId()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");
        var author = Guid.NewGuid();

        var result = await world.AddCaseNoteHandler().Handle(
            new AddCaseNoteCommand(new AddCaseNoteRequest(
                exceptionCase.Id, author, "Checked the till tape.")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CaseId.Should().Be(exceptionCase.Id);
        result.Value.Author.Should().Be(author);
        result.Value.Note.Should().Be("Checked the till tape.");
        world.Notes.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("CaseNote");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(CaseNoteAdded));
        var evt = (CaseNoteAdded)payload;
        evt.CaseNoteId.Should().Be(result.Value.Id);
        evt.ExceptionCaseId.Should().Be(exceptionCase.Id);
        evt.Author.Should().Be(author);
    }

    [Fact]
    public async Task AddCaseNote_UnknownCase_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.AddCaseNoteHandler().Handle(
            new AddCaseNoteCommand(new AddCaseNoteRequest(
                Guid.NewGuid(), Guid.NewGuid(), "Note")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
        world.Notes.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddCaseNote_ToClosedCase_Fails()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");
        exceptionCase.Resolve();
        exceptionCase.Close();

        var result = await world.AddCaseNoteHandler().Handle(
            new AddCaseNoteCommand(new AddCaseNoteRequest(
                exceptionCase.Id, Guid.NewGuid(), "Too late.")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Notes.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddCaseNote_EmptyNote_Fails()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");

        var result = await world.AddCaseNoteHandler().Handle(
            new AddCaseNoteCommand(new AddCaseNoteRequest(
                exceptionCase.Id, Guid.NewGuid(), "")),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task GetCaseNoteById_Succeeds()
    {
        var world = new World();
        var exceptionCase = world.SeedCase("CASE-1", "ANOMALY");
        var note = world.SeedNote(exceptionCase.Id, "First note.");

        var result = await world.GetCaseNoteByIdHandler().Handle(
            new GetCaseNoteByIdQuery(note.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Note.Should().Be("First note.");
    }

    [Fact]
    public async Task ListCaseNotes_ReturnsOnlyThatCasesNotes()
    {
        var world = new World();
        var first = world.SeedCase("CASE-1", "ANOMALY");
        var second = world.SeedCase("CASE-2", "ANOMALY");
        world.SeedNote(first.Id, "One.");
        world.SeedNote(first.Id, "Two.");
        world.SeedNote(second.Id, "Other case.");

        var result = await world.ListCaseNotesHandler().Handle(
            new ListCaseNotesQuery(new PaginationParams(1, 20), first.Id),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Total.Should().Be(2);
        result.Value.Items.Should().OnlyContain(n => n.CaseId == first.Id);
    }

    // ------------------------------------------------------------------
    // AI recommendations.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateAiRecommendation_Succeeds_EmitsAiRecommendationMade_WithRealId()
    {
        var world = new World();
        var entityId = Guid.NewGuid();

        var result = await world.CreateAiRecommendationHandler().Handle(
            new CreateAiRecommendationCommand(new CreateAiRecommendationRequest(
                "PRICE", entityId, "{\"sku\":\"X\",\"price\":95}", 87.5m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.RecommendationType.Should().Be("PRICE");
        result.Value.EntityId.Should().Be(entityId);
        result.Value.Confidence.Should().Be(87.5m);
        result.Value.Status.Should().Be(AiRecommendation.Pending);
        world.Recommendations.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("AiRecommendation");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(AiRecommendationMade));
        var evt = (AiRecommendationMade)payload;
        evt.AiRecommendationId.Should().Be(result.Value.Id);
        evt.Confidence.Should().Be(87.5m);
    }

    [Fact]
    public async Task CreateAiRecommendation_InvalidType_Fails()
    {
        var world = new World();

        var result = await world.CreateAiRecommendationHandler().Handle(
            new CreateAiRecommendationCommand(new CreateAiRecommendationRequest(
                "LOYALTY", Guid.NewGuid(), "{}", null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAiRecommendation_ConfidenceOutOfRange_Fails()
    {
        var world = new World();

        var result = await world.CreateAiRecommendationHandler().Handle(
            new CreateAiRecommendationCommand(new CreateAiRecommendationRequest(
                "PRICE", Guid.NewGuid(), "{}", 101m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ApproveAiRecommendation_Succeeds_WritesApprovalRow_EmitsAiRecommendationApproved()
    {
        var world = new World();
        var recommendation = world.SeedRecommendation("PRICE");
        var approver = Guid.NewGuid();

        var result = await world.ApproveAiRecommendationHandler().Handle(
            new ApproveAiRecommendationCommand(recommendation.Id, approver, "Margin checked."),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(AiRecommendation.Approved);
        world.Approvals.Items.Should().ContainSingle();
        var approval = world.Approvals.Items[0];
        approval.RecommendationId.Should().Be(recommendation.Id);
        approval.Approver.Should().Be(approver);
        approval.Decision.Should().Be(AiApproval.Approved);
        approval.Reason.Should().Be("Margin checked.");
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("AiRecommendation");
        aggregateId.Should().Be(recommendation.Id);
        eventType.Should().Be(nameof(AiRecommendationApproved));
        var evt = (AiRecommendationApproved)payload;
        evt.AiRecommendationId.Should().Be(recommendation.Id);
        evt.ApprovedBy.Should().Be(approver);
    }

    [Fact]
    public async Task ApproveAiRecommendation_Twice_Fails_AndWritesNoSecondApproval()
    {
        var world = new World();
        var recommendation = world.SeedRecommendation("PRICE");
        var approver = Guid.NewGuid();
        await world.ApproveAiRecommendationHandler().Handle(
            new ApproveAiRecommendationCommand(recommendation.Id, approver, null),
            CancellationToken.None);

        var result = await world.ApproveAiRecommendationHandler().Handle(
            new ApproveAiRecommendationCommand(recommendation.Id, approver, null),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Approvals.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task ApproveAiRecommendation_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ApproveAiRecommendationHandler().Handle(
            new ApproveAiRecommendationCommand(Guid.NewGuid(), Guid.NewGuid(), null),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RejectAiRecommendation_Succeeds_WritesApprovalRow_EmitsAiRecommendationRejected()
    {
        var world = new World();
        var recommendation = world.SeedRecommendation("STOCK");
        var rejector = Guid.NewGuid();

        var result = await world.RejectAiRecommendationHandler().Handle(
            new RejectAiRecommendationCommand(recommendation.Id, rejector, "Too risky."),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(AiRecommendation.Rejected);
        world.Approvals.Items.Should().ContainSingle();
        var approval = world.Approvals.Items[0];
        approval.RecommendationId.Should().Be(recommendation.Id);
        approval.Approver.Should().Be(rejector);
        approval.Decision.Should().Be(AiApproval.Rejected);
        approval.Reason.Should().Be("Too risky.");
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("AiRecommendation");
        aggregateId.Should().Be(recommendation.Id);
        eventType.Should().Be(nameof(AiRecommendationRejected));
        var evt = (AiRecommendationRejected)payload;
        evt.RejectedBy.Should().Be(rejector);
        evt.Reason.Should().Be("Too risky.");
    }

    [Fact]
    public async Task RejectAiRecommendation_AfterApprove_Fails()
    {
        var world = new World();
        var recommendation = world.SeedRecommendation("STOCK");
        var approver = Guid.NewGuid();
        await world.ApproveAiRecommendationHandler().Handle(
            new ApproveAiRecommendationCommand(recommendation.Id, approver, null),
            CancellationToken.None);

        var result = await world.RejectAiRecommendationHandler().Handle(
            new RejectAiRecommendationCommand(recommendation.Id, approver, null),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Approvals.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task MarkExecutedAiRecommendation_FromApproved_Succeeds_EmitsAiRecommendationExecuted()
    {
        var world = new World();
        var recommendation = world.SeedRecommendation("FINANCE");
        var approver = Guid.NewGuid();
        await world.ApproveAiRecommendationHandler().Handle(
            new ApproveAiRecommendationCommand(recommendation.Id, approver, null),
            CancellationToken.None);

        var result = await world.MarkExecutedAiRecommendationHandler().Handle(
            new MarkExecutedAiRecommendationCommand(recommendation.Id),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(AiRecommendation.Executed);
        world.Outbox.Written.Should().HaveCount(2);
        world.Outbox.Written[1].EventType.Should().Be(nameof(AiRecommendationExecuted));
    }

    [Fact]
    public async Task MarkExecutedAiRecommendation_FromPending_Fails()
    {
        var world = new World();
        var recommendation = world.SeedRecommendation("FINANCE");

        var result = await world.MarkExecutedAiRecommendationHandler().Handle(
            new MarkExecutedAiRecommendationCommand(recommendation.Id),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAiRecommendationById_Succeeds()
    {
        var world = new World();
        var recommendation = world.SeedRecommendation("PRICE");

        var result = await world.GetAiRecommendationByIdHandler().Handle(
            new GetAiRecommendationByIdQuery(recommendation.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(recommendation.Id);
    }

    [Fact]
    public async Task ListAiRecommendations_FiltersByTypeAndStatus()
    {
        var world = new World();
        var approved = world.SeedRecommendation("PRICE");
        approved.Approve();
        world.SeedRecommendation("STOCK");
        world.SeedRecommendation("PRICE");

        var byType = await world.ListAiRecommendationsHandler().Handle(
            new ListAiRecommendationsQuery(new PaginationParams(1, 20), "PRICE", null, null),
            CancellationToken.None);
        byType.Value!.Total.Should().Be(2);

        var byStatus = await world.ListAiRecommendationsHandler().Handle(
            new ListAiRecommendationsQuery(new PaginationParams(1, 20), null, null, "APPROVED"),
            CancellationToken.None);
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(approved.Id);
    }

    [Fact]
    public async Task GetAiApprovalById_Succeeds()
    {
        var world = new World();
        var recommendation = world.SeedRecommendation("PRICE");
        var approver = Guid.NewGuid();
        await world.ApproveAiRecommendationHandler().Handle(
            new ApproveAiRecommendationCommand(recommendation.Id, approver, null),
            CancellationToken.None);
        var approval = world.Approvals.Items[0];

        var result = await world.GetAiApprovalByIdHandler().Handle(
            new GetAiApprovalByIdQuery(approval.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Approver.Should().Be(approver);
        result.Value.Decision.Should().Be(AiApproval.Approved);
    }

    [Fact]
    public async Task GetAiApprovalById_UnknownId_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetAiApprovalByIdHandler().Handle(
            new GetAiApprovalByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListAiApprovals_FiltersByRecommendationAndDecision()
    {
        var world = new World();
        var first = world.SeedRecommendation("PRICE");
        var second = world.SeedRecommendation("STOCK");
        var approver = Guid.NewGuid();
        await world.ApproveAiRecommendationHandler().Handle(
            new ApproveAiRecommendationCommand(first.Id, approver, null),
            CancellationToken.None);
        await world.RejectAiRecommendationHandler().Handle(
            new RejectAiRecommendationCommand(second.Id, approver, null),
            CancellationToken.None);

        var byRecommendation = await world.ListAiApprovalsHandler().Handle(
            new ListAiApprovalsQuery(new PaginationParams(1, 20), first.Id, null, null),
            CancellationToken.None);
        byRecommendation.Value!.Total.Should().Be(1);
        byRecommendation.Value.Items[0].Decision.Should().Be(AiApproval.Approved);

        var byDecision = await world.ListAiApprovalsHandler().Handle(
            new ListAiApprovalsQuery(new PaginationParams(1, 20), null, null, "REJECTED"),
            CancellationToken.None);
        byDecision.Value!.Total.Should().Be(1);
        byDecision.Value.Items[0].RecommendationId.Should().Be(second.Id);
    }

    // ------------------------------------------------------------------
    // Audit events.
    // ------------------------------------------------------------------

    [Fact]
    public async Task RecordAuditEvent_Succeeds_NoOutboxEvent()
    {
        var world = new World();
        var actorId = Guid.NewGuid();
        var entityId = Guid.NewGuid();

        var result = await world.RecordAuditEventHandler().Handle(
            new RecordAuditEventCommand(new RecordAuditEventRequest(
                actorId, "CASE_CLOSED", "ExceptionCase", entityId,
                "{\"status\":\"RESOLVED\"}", "{\"status\":\"CLOSED\"}")),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.ActorId.Should().Be(actorId);
        result.Value.Action.Should().Be("CASE_CLOSED");
        result.Value.EntityType.Should().Be("ExceptionCase");
        result.Value.EntityId.Should().Be(entityId);
        world.AuditEvents.Items.Should().ContainSingle();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task RecordAuditEvent_InvalidAction_Fails()
    {
        var world = new World();

        var result = await world.RecordAuditEventHandler().Handle(
            new RecordAuditEventCommand(new RecordAuditEventRequest(
                Guid.NewGuid(), "", "ExceptionCase", Guid.NewGuid(), null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.AuditEvents.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAuditEventById_Succeeds()
    {
        var world = new World();
        var auditEvent = world.SeedAuditEvent("CASE_CLOSED", "ExceptionCase");

        var result = await world.GetAuditEventByIdHandler().Handle(
            new GetAuditEventByIdQuery(auditEvent.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Action.Should().Be("CASE_CLOSED");
    }

    [Fact]
    public async Task ListAuditEvents_FiltersByActorAndAction()
    {
        var world = new World();
        var actor = Guid.NewGuid();
        world.SeedAuditEvent("CASE_CLOSED", "ExceptionCase", actor);
        world.SeedAuditEvent("CASE_OPENED", "ExceptionCase", actor);
        world.SeedAuditEvent("CASE_CLOSED", "ExceptionCase", Guid.NewGuid());

        var byActor = await world.ListAuditEventsHandler().Handle(
            new ListAuditEventsQuery(new PaginationParams(1, 20), actor, null, null, null),
            CancellationToken.None);
        byActor.Value!.Total.Should().Be(2);

        var byAction = await world.ListAuditEventsHandler().Handle(
            new ListAuditEventsQuery(new PaginationParams(1, 20), null, "CASE_OPENED", null, null),
            CancellationToken.None);
        byAction.Value!.Total.Should().Be(1);
    }

    // ------------------------------------------------------------------
    // World + fakes.
    // ------------------------------------------------------------------

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; }

        public FakeAnomalyEventRepository Anomalies { get; }
        public FakeExceptionCaseRepository Cases { get; }
        public FakeCaseNoteRepository Notes { get; }
        public FakeAiRecommendationRepository Recommendations { get; }
        public FakeAiApprovalRepository Approvals { get; }
        public FakeAuditEventRepository AuditEvents { get; }

        public World()
        {
            Anomalies = new FakeAnomalyEventRepository(Db.Anomalies);
            Cases = new FakeExceptionCaseRepository(Db.Cases);
            Notes = new FakeCaseNoteRepository(Db.Notes);
            Recommendations = new FakeAiRecommendationRepository(Db.Recommendations);
            Approvals = new FakeAiApprovalRepository(Db.Approvals);
            AuditEvents = new FakeAuditEventRepository(Db.AuditEvents);
            Uow = new FakeUnitOfWork();
            Uow.RegisterFlush(Anomalies.Flush);
            Uow.RegisterFlush(Cases.Flush);
            Uow.RegisterFlush(Notes.Flush);
            Uow.RegisterFlush(Recommendations.Flush);
            Uow.RegisterFlush(Approvals.Flush);
            Uow.RegisterFlush(AuditEvents.Flush);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- seeds ---------------------------------------------------------

        public AnomalyEvent SeedAnomaly(string ruleCode, string entityType,
            string? severity = null)
        {
            var anomaly = AnomalyEvent.Create(ruleCode, entityType, Guid.NewGuid(), severity, null).Value!;
            Anomalies.Seed(anomaly);
            return anomaly;
        }

        public ExceptionCase SeedCase(string caseNumber, string sourceType, Guid? assignedTo = null)
        {
            var exceptionCase = ExceptionCase.Create(
                caseNumber, sourceType, Guid.NewGuid(), "Title " + caseNumber, assignedTo).Value!;
            Cases.Seed(exceptionCase);
            return exceptionCase;
        }

        public CaseNote SeedNote(Guid caseId, string note)
        {
            var caseNote = CaseNote.Create(caseId, Guid.NewGuid(), note).Value!;
            Notes.Seed(caseNote);
            return caseNote;
        }

        public AiRecommendation SeedRecommendation(string recommendationType)
        {
            var recommendation = AiRecommendation.Create(
                recommendationType, Guid.NewGuid(), "{}", null).Value!;
            Recommendations.Seed(recommendation);
            return recommendation;
        }

        public AuditEvent SeedAuditEvent(string action, string entityType, Guid? actorId = null)
        {
            var auditEvent = AuditEvent.Create(
                actorId ?? Guid.NewGuid(), action, entityType, Guid.NewGuid(), null, null).Value!;
            AuditEvents.Seed(auditEvent);
            return auditEvent;
        }

        // -- handler factories -------------------------------------------

        public CreateAnomalyEventCommandHandler CreateAnomalyEventHandler() =>
            new(Anomalies, Uow, Outbox, Tenant);
        public StartInvestigationAnomalyEventCommandHandler StartInvestigationAnomalyEventHandler() =>
            new(Anomalies, Uow);
        public ResolveAnomalyEventCommandHandler ResolveAnomalyEventHandler() =>
            new(Anomalies, Uow, Outbox, Tenant);
        public DismissAnomalyEventCommandHandler DismissAnomalyEventHandler() =>
            new(Anomalies, Uow, Outbox, Tenant);
        public GetAnomalyEventByIdQueryHandler GetAnomalyEventByIdHandler() =>
            new(Anomalies);
        public ListAnomalyEventsQueryHandler ListAnomalyEventsHandler() =>
            new(Anomalies);

        public CreateExceptionCaseCommandHandler CreateExceptionCaseHandler() =>
            new(Cases, Uow, Outbox, Tenant);
        public UpdateExceptionCaseCommandHandler UpdateExceptionCaseHandler() =>
            new(Cases, Uow);
        public AssignExceptionCaseCommandHandler AssignExceptionCaseHandler() =>
            new(Cases, Uow, Outbox, Tenant);
        public StartInvestigationExceptionCaseCommandHandler StartInvestigationExceptionCaseHandler() =>
            new(Cases, Uow);
        public ResolveExceptionCaseCommandHandler ResolveExceptionCaseHandler() =>
            new(Cases, Uow, Outbox, Tenant);
        public CloseExceptionCaseCommandHandler CloseExceptionCaseHandler() =>
            new(Cases, Uow, Outbox, Tenant);
        public DeleteExceptionCaseCommandHandler DeleteExceptionCaseHandler() =>
            new(Cases, Uow);
        public GetExceptionCaseByIdQueryHandler GetExceptionCaseByIdHandler() =>
            new(Cases);
        public ListExceptionCasesQueryHandler ListExceptionCasesHandler() =>
            new(Cases);

        public AddCaseNoteCommandHandler AddCaseNoteHandler() =>
            new(Cases, Notes, Uow, Outbox, Tenant);
        public GetCaseNoteByIdQueryHandler GetCaseNoteByIdHandler() =>
            new(Notes);
        public ListCaseNotesQueryHandler ListCaseNotesHandler() =>
            new(Notes);

        public CreateAiRecommendationCommandHandler CreateAiRecommendationHandler() =>
            new(Recommendations, Uow, Outbox, Tenant);
        public ApproveAiRecommendationCommandHandler ApproveAiRecommendationHandler() =>
            new(Recommendations, Approvals, Uow, Outbox, Tenant);
        public RejectAiRecommendationCommandHandler RejectAiRecommendationHandler() =>
            new(Recommendations, Approvals, Uow, Outbox, Tenant);
        public MarkExecutedAiRecommendationCommandHandler MarkExecutedAiRecommendationHandler() =>
            new(Recommendations, Uow, Outbox, Tenant);
        public GetAiRecommendationByIdQueryHandler GetAiRecommendationByIdHandler() =>
            new(Recommendations);
        public ListAiRecommendationsQueryHandler ListAiRecommendationsHandler() =>
            new(Recommendations);
        public GetAiApprovalByIdQueryHandler GetAiApprovalByIdHandler() =>
            new(Approvals);
        public ListAiApprovalsQueryHandler ListAiApprovalsHandler() =>
            new(Approvals);

        public RecordAuditEventCommandHandler RecordAuditEventHandler() =>
            new(AuditEvents, Uow);
        public GetAuditEventByIdQueryHandler GetAuditEventByIdHandler() =>
            new(AuditEvents);
        public ListAuditEventsQueryHandler ListAuditEventsHandler() =>
            new(AuditEvents);
    }
}

internal sealed class FakeDatabase
{
    public List<AnomalyEvent> Anomalies { get; } = new();
    public List<ExceptionCase> Cases { get; } = new();
    public List<CaseNote> Notes { get; } = new();
    public List<AiRecommendation> Recommendations { get; } = new();
    public List<AiApproval> Approvals { get; } = new();
    public List<AuditEvent> AuditEvents { get; } = new();
}

/// <summary>
/// Generic in-memory stand-in for <see cref="IRepository{T}"/>.
/// Mirrors the EF behaviour the handlers rely on: Add assigns a Guid id when
/// the entity has none yet (EF Core generates Guid keys on Add), ListAsync
/// filters, orders deterministically (CreatedAt, then Id) and pages.
/// TenantId is NOT stamped here — the DbContext owns stamping in production.
///
/// One deliberate EF behaviour is staged, not immediate: <see cref="Add"/>
/// holds the entity in a pending list until <see cref="Flush"/> (called by
/// the fake unit of work's SaveChangesAsync), because EF Core queries do
/// not see entities added but not yet saved. <see cref="Remove"/> takes
/// effect immediately (EF Core queries exclude Deleted entities), and
/// <see cref="Seed"/> bypasses staging for test seeds.
/// </summary>
internal class InMemoryRepository<T> : IRepository<T> where T : class
{
    private readonly List<T> _store;
    private readonly List<T> _pending = new();

    public InMemoryRepository() : this(new List<T>())
    {
    }

    public InMemoryRepository(List<T> store)
    {
        _store = store;
    }

    public IReadOnlyList<T> Items => _store;

    public void Seed(T entity)
    {
        _store.Add(entity);
    }

    public void Flush()
    {
        foreach (var entity in _pending)
        {
            _store.Add(entity);
        }

        _pending.Clear();
    }

    public Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var found = _store.FirstOrDefault(e => ReadId(e) == id);
        return Task.FromResult(found);
    }

    public Task<bool> ExistsAsync(
        Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        return Task.FromResult(_store.Any(predicate.Compile()));
    }

    public Task<PagedResult<T>> ListAsync(
        Expression<Func<T, bool>>? predicate, PaginationParams paging,
        CancellationToken ct = default)
    {
        IEnumerable<T> query = _store;
        if (predicate is not null)
        {
            var compiled = predicate.Compile();
            query = query.Where(compiled);
        }

        var ordered = query
            .OrderBy(ReadCreatedAt)
            .ThenBy(ReadId)
            .ToList();
        var page = paging.NormalizedPage;
        var pageSize = paging.NormalizedPageSize;
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new PagedResult<T>(items, page, pageSize, ordered.Count));
    }

    public void Add(T entity)
    {
        if (ReadId(entity) == Guid.Empty)
        {
            WriteId(entity, Guid.NewGuid());
        }

        _pending.Add(entity);
    }

    public void Remove(T entity)
    {
        _store.Remove(entity);
        _pending.Remove(entity);
    }

    private static Guid ReadId(T entity)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name} has no Id property.");
        return (Guid)prop.GetValue(entity)!;
    }

    private static void WriteId(T entity, Guid id)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        var setter = prop.GetSetMethod(nonPublic: true)
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        setter.Invoke(entity, new object[] { id });
    }

    private static DateTimeOffset ReadCreatedAt(T entity)
    {
        var prop = typeof(T).GetProperty("CreatedAt");
        return prop is null ? DateTimeOffset.MinValue : (DateTimeOffset)prop.GetValue(entity)!;
    }
}

/// <summary>
/// One fake per aggregate interface: the aggregate interfaces are empty
/// extensions of IRepository&lt;T&gt;, so each fake is just the generic
/// in-memory repository typed to that aggregate's interface.
/// </summary>
internal sealed class FakeAnomalyEventRepository : InMemoryRepository<AnomalyEvent>,
    IAnomalyEventRepository
{
    public FakeAnomalyEventRepository(List<AnomalyEvent> store) : base(store)
    {
    }
}

internal sealed class FakeExceptionCaseRepository : InMemoryRepository<ExceptionCase>,
    IExceptionCaseRepository
{
    public FakeExceptionCaseRepository(List<ExceptionCase> store) : base(store)
    {
    }
}

internal sealed class FakeCaseNoteRepository : InMemoryRepository<CaseNote>,
    ICaseNoteRepository
{
    public FakeCaseNoteRepository(List<CaseNote> store) : base(store)
    {
    }
}

internal sealed class FakeAiRecommendationRepository : InMemoryRepository<AiRecommendation>,
    IAiRecommendationRepository
{
    public FakeAiRecommendationRepository(List<AiRecommendation> store) : base(store)
    {
    }
}

internal sealed class FakeAiApprovalRepository : InMemoryRepository<AiApproval>,
    IAiApprovalRepository
{
    public FakeAiApprovalRepository(List<AiApproval> store) : base(store)
    {
    }
}

internal sealed class FakeAuditEventRepository : InMemoryRepository<AuditEvent>,
    IAuditEventRepository
{
    public FakeAuditEventRepository(List<AuditEvent> store) : base(store)
    {
    }
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCalls { get; private set; }

    private readonly List<Action> _flush = new();

    public void RegisterFlush(Action flush) => _flush.Add(flush);

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveChangesCalls++;
        foreach (var flush in _flush)
        {
            flush();
        }

        return Task.FromResult(1);
    }
}

internal sealed class RecordingOutboxWriter : IOutboxWriter
{
    public List<(string AggregateType, Guid AggregateId, string EventType, object Payload)> Written { get; } = new();

    public Task AddAsync(
        string aggregateType, Guid aggregateId, string eventType, object payload,
        CancellationToken ct = default)
    {
        Written.Add((aggregateType, aggregateId, eventType, payload));
        return Task.CompletedTask;
    }
}
