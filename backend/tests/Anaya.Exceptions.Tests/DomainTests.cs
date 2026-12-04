using Anaya.Exceptions.Domain;
using FluentAssertions;
using Xunit;

namespace Anaya.Exceptions.Tests;

/// <summary>
/// Domain tests for the Exceptions service: every entity factory (valid +
/// each validation failure), the Id-fix proof (the outbox aggregate id
/// must equal the entity id, because the id is assigned in the private
/// constructor), and the lifecycles — anomaly OPEN → INVESTIGATING →
/// RESOLVED, or OPEN/INVESTIGATING → DISMISSED (an anomaly once raised is
/// never edited, only moved); case OPEN → INVESTIGATING → RESOLVED →
/// CLOSED (only the title is editable, and only while the case is being
/// worked; closing records ClosedAt and is terminal; only an OPEN case is
/// ever deleted); case note append-only (never edited, never deleted);
/// AI recommendation PENDING → APPROVED → EXECUTED, or PENDING → REJECTED
/// (a person approves or rejects; approval never applies anything — the
/// recommendation itself never moves, and only an APPROVED recommendation
/// can be marked EXECUTED); approval decision a recorded decision (never
/// edited, never deleted); audit event append-only (RQ-53, never changed,
/// only added).
/// </summary>
public sealed class DomainTests
{
    // ------------------------------------------------------------------
    // AnomalyEvent.
    // ------------------------------------------------------------------

    [Fact]
    public void AnomalyEvent_Create_Succeeds_AsOpen_WithDefaults()
    {
        var entityId = Guid.NewGuid();

        var result = AnomalyEvent.Create("A01", "POS_SALE", entityId, null, null);

        result.IsSuccess.Should().BeTrue();
        var anomaly = result.Value!;
        anomaly.Id.Should().NotBe(Guid.Empty);
        anomaly.RuleCode.Should().Be("A01");
        anomaly.EntityType.Should().Be("POS_SALE");
        anomaly.EntityId.Should().Be(entityId);
        anomaly.Severity.Should().Be(AnomalyEvent.Medium);
        anomaly.Payload.Should().Be("{}");
        anomaly.Status.Should().Be(AnomalyEvent.Open);
        anomaly.DetectedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void AnomalyEvent_Create_Severity_IsNormalizedToUpper()
    {
        var anomaly = AnomalyEvent.Create("A02", "POS_SALE", Guid.NewGuid(), "high", "{}").Value!;

        anomaly.Severity.Should().Be(AnomalyEvent.High);
    }

    [Fact]
    public void AnomalyEvent_Create_EachSeverity_Succeeds()
    {
        AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), "LOW", null).IsSuccess.Should().BeTrue();
        AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), "MEDIUM", null).IsSuccess.Should().BeTrue();
        AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), "HIGH", null).IsSuccess.Should().BeTrue();
        AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), "CRITICAL", null).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void AnomalyEvent_Create_EmptyRuleCode_Fails()
    {
        AnomalyEvent.Create("", "POS_SALE", Guid.NewGuid(), null, null).IsFailure.Should().BeTrue();
        AnomalyEvent.Create("   ", "POS_SALE", Guid.NewGuid(), null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AnomalyEvent_Create_EmptyEntityType_Fails()
    {
        AnomalyEvent.Create("A01", "", Guid.NewGuid(), null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AnomalyEvent_Create_EmptyEntityId_Fails()
    {
        AnomalyEvent.Create("A01", "POS_SALE", Guid.Empty, null, null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AnomalyEvent_Create_InvalidSeverity_Fails()
    {
        AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), "URGENT", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AnomalyEvent_Create_TwoAnomalies_HaveDistinctIds()
    {
        var first = AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), null, null).Value!;
        var second = AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), null, null).Value!;

        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void AnomalyEvent_StartInvestigation_FromOpen_Succeeds()
    {
        var anomaly = AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), null, null).Value!;

        var result = anomaly.StartInvestigation();

        result.IsSuccess.Should().BeTrue();
        anomaly.Status.Should().Be(AnomalyEvent.Investigating);
    }

    [Fact]
    public void AnomalyEvent_StartInvestigation_FromInvestigating_Fails()
    {
        var anomaly = AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), null, null).Value!;
        anomaly.StartInvestigation();

        anomaly.StartInvestigation().IsFailure.Should().BeTrue();
        anomaly.Status.Should().Be(AnomalyEvent.Investigating);
    }

    [Fact]
    public void AnomalyEvent_Resolve_FromOpen_Succeeds()
    {
        var anomaly = AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), null, null).Value!;

        var result = anomaly.Resolve();

        result.IsSuccess.Should().BeTrue();
        anomaly.Status.Should().Be(AnomalyEvent.Resolved);
    }

    [Fact]
    public void AnomalyEvent_Resolve_FromInvestigating_Succeeds()
    {
        var anomaly = AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), null, null).Value!;
        anomaly.StartInvestigation();

        anomaly.Resolve().IsSuccess.Should().BeTrue();
        anomaly.Status.Should().Be(AnomalyEvent.Resolved);
    }

    [Fact]
    public void AnomalyEvent_Resolve_FromResolved_Fails()
    {
        var anomaly = AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), null, null).Value!;
        anomaly.Resolve();

        anomaly.Resolve().IsFailure.Should().BeTrue();
        anomaly.Status.Should().Be(AnomalyEvent.Resolved);
    }

    [Fact]
    public void AnomalyEvent_Dismiss_FromOpen_Succeeds()
    {
        var anomaly = AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), null, null).Value!;

        var result = anomaly.Dismiss();

        result.IsSuccess.Should().BeTrue();
        anomaly.Status.Should().Be(AnomalyEvent.Dismissed);
    }

    [Fact]
    public void AnomalyEvent_Dismiss_FromResolved_Fails()
    {
        var anomaly = AnomalyEvent.Create("A01", "POS_SALE", Guid.NewGuid(), null, null).Value!;
        anomaly.Resolve();

        anomaly.Dismiss().IsFailure.Should().BeTrue();
        anomaly.Status.Should().Be(AnomalyEvent.Resolved);
    }

    // ------------------------------------------------------------------
    // ExceptionCase.
    // ------------------------------------------------------------------

    [Fact]
    public void ExceptionCase_Create_Succeeds_AsOpen()
    {
        var sourceId = Guid.NewGuid();
        var assignedTo = Guid.NewGuid();

        var result = ExceptionCase.Create("CASE-1", "ANOMALY", sourceId, "Refund fraud suspected", assignedTo);

        result.IsSuccess.Should().BeTrue();
        var exceptionCase = result.Value!;
        exceptionCase.Id.Should().NotBe(Guid.Empty);
        exceptionCase.CaseNumber.Should().Be("CASE-1");
        exceptionCase.SourceType.Should().Be("ANOMALY");
        exceptionCase.SourceId.Should().Be(sourceId);
        exceptionCase.Title.Should().Be("Refund fraud suspected");
        exceptionCase.Status.Should().Be(ExceptionCase.Open);
        exceptionCase.AssignedTo.Should().Be(assignedTo);
        exceptionCase.OpenedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        exceptionCase.ClosedAt.Should().BeNull();
    }

    [Fact]
    public void ExceptionCase_Create_WithoutAssignee_Succeeds()
    {
        var result = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.AssignedTo.Should().BeNull();
    }

    [Fact]
    public void ExceptionCase_Create_EmptyCaseNumber_Fails()
    {
        ExceptionCase.Create("", "ANOMALY", Guid.NewGuid(), "Title", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExceptionCase_Create_EmptySourceType_Fails()
    {
        ExceptionCase.Create("CASE-1", "", Guid.NewGuid(), "Title", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExceptionCase_Create_EmptySourceId_Fails()
    {
        ExceptionCase.Create("CASE-1", "ANOMALY", Guid.Empty, "Title", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExceptionCase_Create_EmptyTitle_Fails()
    {
        ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExceptionCase_Create_EmptyAssignedTo_Fails()
    {
        ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", Guid.Empty).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExceptionCase_Create_TwoCases_HaveDistinctIds()
    {
        var first = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;
        var second = ExceptionCase.Create("CASE-2", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;

        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void ExceptionCase_Update_FromOpen_Succeeds()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Old title", null).Value!;

        var result = exceptionCase.Update("New title");

        result.IsSuccess.Should().BeTrue();
        exceptionCase.Title.Should().Be("New title");
    }

    [Fact]
    public void ExceptionCase_Update_FromInvestigating_Succeeds()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Old title", null).Value!;
        exceptionCase.StartInvestigation();

        exceptionCase.Update("New title").IsSuccess.Should().BeTrue();
        exceptionCase.Title.Should().Be("New title");
    }

    [Fact]
    public void ExceptionCase_Update_FromResolved_Fails()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;
        exceptionCase.Resolve();

        exceptionCase.Update("New title").IsFailure.Should().BeTrue();
        exceptionCase.Title.Should().Be("Title");
    }

    [Fact]
    public void ExceptionCase_Update_EmptyTitle_Fails()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;

        exceptionCase.Update("").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExceptionCase_Assign_FromOpen_Succeeds()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;
        var assignee = Guid.NewGuid();

        var result = exceptionCase.Assign(assignee);

        result.IsSuccess.Should().BeTrue();
        exceptionCase.AssignedTo.Should().Be(assignee);
    }

    [Fact]
    public void ExceptionCase_Assign_FromResolved_Fails()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;
        exceptionCase.Resolve();

        exceptionCase.Assign(Guid.NewGuid()).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExceptionCase_Assign_EmptyAssignee_Fails()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;

        exceptionCase.Assign(Guid.Empty).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExceptionCase_StartInvestigation_FromOpen_Succeeds()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;

        exceptionCase.StartInvestigation().IsSuccess.Should().BeTrue();
        exceptionCase.Status.Should().Be(ExceptionCase.Investigating);
    }

    [Fact]
    public void ExceptionCase_StartInvestigation_Twice_Fails()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;
        exceptionCase.StartInvestigation();

        exceptionCase.StartInvestigation().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExceptionCase_Resolve_FromOpen_Succeeds()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;

        exceptionCase.Resolve().IsSuccess.Should().BeTrue();
        exceptionCase.Status.Should().Be(ExceptionCase.Resolved);
    }

    [Fact]
    public void ExceptionCase_Resolve_FromClosed_Fails()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;
        exceptionCase.Resolve();
        exceptionCase.Close();

        exceptionCase.Resolve().IsFailure.Should().BeTrue();
    }

    [Fact]
    public void ExceptionCase_Close_FromResolved_Succeeds_AndRecordsClosedAt()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;
        exceptionCase.Resolve();

        var result = exceptionCase.Close();

        result.IsSuccess.Should().BeTrue();
        exceptionCase.Status.Should().Be(ExceptionCase.Closed);
        exceptionCase.ClosedAt.Should().NotBeNull();
        exceptionCase.ClosedAt!.Value.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void ExceptionCase_Close_FromOpen_Fails()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;

        exceptionCase.Close().IsFailure.Should().BeTrue();
        exceptionCase.Status.Should().Be(ExceptionCase.Open);
        exceptionCase.ClosedAt.Should().BeNull();
    }

    [Fact]
    public void ExceptionCase_Close_Twice_Fails()
    {
        var exceptionCase = ExceptionCase.Create("CASE-1", "ANOMALY", Guid.NewGuid(), "Title", null).Value!;
        exceptionCase.Resolve();
        exceptionCase.Close();

        exceptionCase.Close().IsFailure.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // CaseNote.
    // ------------------------------------------------------------------

    [Fact]
    public void CaseNote_Create_Succeeds()
    {
        var caseId = Guid.NewGuid();
        var author = Guid.NewGuid();

        var result = CaseNote.Create(caseId, author, "Checked the till tape.");

        result.IsSuccess.Should().BeTrue();
        var note = result.Value!;
        note.Id.Should().NotBe(Guid.Empty);
        note.CaseId.Should().Be(caseId);
        note.Author.Should().Be(author);
        note.Note.Should().Be("Checked the till tape.");
    }

    [Fact]
    public void CaseNote_Create_TrimsNote()
    {
        var note = CaseNote.Create(Guid.NewGuid(), Guid.NewGuid(), "  Checked.  ").Value!;

        note.Note.Should().Be("Checked.");
    }

    [Fact]
    public void CaseNote_Create_EmptyCaseId_Fails()
    {
        CaseNote.Create(Guid.Empty, Guid.NewGuid(), "Note").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void CaseNote_Create_EmptyAuthor_Fails()
    {
        CaseNote.Create(Guid.NewGuid(), Guid.Empty, "Note").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void CaseNote_Create_EmptyNote_Fails()
    {
        CaseNote.Create(Guid.NewGuid(), Guid.NewGuid(), "").IsFailure.Should().BeTrue();
        CaseNote.Create(Guid.NewGuid(), Guid.NewGuid(), "   ").IsFailure.Should().BeTrue();
    }

    [Fact]
    public void CaseNote_Create_TwoNotes_HaveDistinctIds()
    {
        var first = CaseNote.Create(Guid.NewGuid(), Guid.NewGuid(), "One").Value!;
        var second = CaseNote.Create(Guid.NewGuid(), Guid.NewGuid(), "Two").Value!;

        first.Id.Should().NotBe(second.Id);
    }

    // ------------------------------------------------------------------
    // AiRecommendation.
    // ------------------------------------------------------------------

    [Fact]
    public void AiRecommendation_Create_Succeeds_AsPending()
    {
        var entityId = Guid.NewGuid();

        var result = AiRecommendation.Create("PRICE", entityId, "{\"sku\":\"X\",\"price\":95}", 87.5m);

        result.IsSuccess.Should().BeTrue();
        var recommendation = result.Value!;
        recommendation.Id.Should().NotBe(Guid.Empty);
        recommendation.RecommendationType.Should().Be("PRICE");
        recommendation.EntityId.Should().Be(entityId);
        recommendation.Payload.Should().Be("{\"sku\":\"X\",\"price\":95}");
        recommendation.Confidence.Should().Be(87.5m);
        recommendation.Status.Should().Be(AiRecommendation.Pending);
    }

    [Fact]
    public void AiRecommendation_Create_WithoutConfidence_Succeeds()
    {
        var result = AiRecommendation.Create("STOCK", Guid.NewGuid(), "{}", null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Confidence.Should().BeNull();
    }

    [Fact]
    public void AiRecommendation_Create_ConfidenceBounds_Succeed()
    {
        AiRecommendation.Create("STOCK", Guid.NewGuid(), "{}", 0m).IsSuccess.Should().BeTrue();
        AiRecommendation.Create("STOCK", Guid.NewGuid(), "{}", 100m).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void AiRecommendation_Create_EachType_Succeeds()
    {
        AiRecommendation.Create("STOCK", Guid.NewGuid(), "{}", null).IsSuccess.Should().BeTrue();
        AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", null).IsSuccess.Should().BeTrue();
        AiRecommendation.Create("PAYMENT", Guid.NewGuid(), "{}", null).IsSuccess.Should().BeTrue();
        AiRecommendation.Create("FINANCE", Guid.NewGuid(), "{}", null).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void AiRecommendation_Create_InvalidType_Fails()
    {
        AiRecommendation.Create("LOYALTY", Guid.NewGuid(), "{}", null).IsFailure.Should().BeTrue();
        AiRecommendation.Create("", Guid.NewGuid(), "{}", null).IsFailure.Should().BeTrue();
        AiRecommendation.Create("price", Guid.NewGuid(), "{}", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AiRecommendation_Create_EmptyEntityId_Fails()
    {
        AiRecommendation.Create("PRICE", Guid.Empty, "{}", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AiRecommendation_Create_EmptyPayload_Fails()
    {
        AiRecommendation.Create("PRICE", Guid.NewGuid(), "", null).IsFailure.Should().BeTrue();
        AiRecommendation.Create("PRICE", Guid.NewGuid(), "   ", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AiRecommendation_Create_ConfidenceBelowZero_Fails()
    {
        AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", -0.01m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AiRecommendation_Create_ConfidenceAboveHundred_Fails()
    {
        AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", 100.01m).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AiRecommendation_Create_TwoRecommendations_HaveDistinctIds()
    {
        var first = AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", null).Value!;
        var second = AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", null).Value!;

        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void AiRecommendation_Approve_FromPending_Succeeds()
    {
        var recommendation = AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", null).Value!;

        var result = recommendation.Approve();

        result.IsSuccess.Should().BeTrue();
        recommendation.Status.Should().Be(AiRecommendation.Approved);
    }

    [Fact]
    public void AiRecommendation_Approve_Twice_Fails()
    {
        var recommendation = AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", null).Value!;
        recommendation.Approve();

        recommendation.Approve().IsFailure.Should().BeTrue();
        recommendation.Status.Should().Be(AiRecommendation.Approved);
    }

    [Fact]
    public void AiRecommendation_Reject_FromPending_Succeeds()
    {
        var recommendation = AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", null).Value!;

        var result = recommendation.Reject();

        result.IsSuccess.Should().BeTrue();
        recommendation.Status.Should().Be(AiRecommendation.Rejected);
    }

    [Fact]
    public void AiRecommendation_Reject_AfterApprove_Fails()
    {
        var recommendation = AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", null).Value!;
        recommendation.Approve();

        recommendation.Reject().IsFailure.Should().BeTrue();
        recommendation.Status.Should().Be(AiRecommendation.Approved);
    }

    [Fact]
    public void AiRecommendation_MarkExecuted_FromApproved_Succeeds()
    {
        var recommendation = AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", null).Value!;
        recommendation.Approve();

        var result = recommendation.MarkExecuted();

        result.IsSuccess.Should().BeTrue();
        recommendation.Status.Should().Be(AiRecommendation.Executed);
    }

    [Fact]
    public void AiRecommendation_MarkExecuted_FromPending_Fails()
    {
        var recommendation = AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", null).Value!;

        recommendation.MarkExecuted().IsFailure.Should().BeTrue();
        recommendation.Status.Should().Be(AiRecommendation.Pending);
    }

    [Fact]
    public void AiRecommendation_MarkExecuted_FromRejected_Fails()
    {
        var recommendation = AiRecommendation.Create("PRICE", Guid.NewGuid(), "{}", null).Value!;
        recommendation.Reject();

        recommendation.MarkExecuted().IsFailure.Should().BeTrue();
        recommendation.Status.Should().Be(AiRecommendation.Rejected);
    }

    // ------------------------------------------------------------------
    // AiApproval.
    // ------------------------------------------------------------------

    [Fact]
    public void AiApproval_Create_Succeeds()
    {
        var recommendationId = Guid.NewGuid();
        var approver = Guid.NewGuid();

        var result = AiApproval.Create(recommendationId, approver, "APPROVED", "Margin checked.");

        result.IsSuccess.Should().BeTrue();
        var approval = result.Value!;
        approval.Id.Should().NotBe(Guid.Empty);
        approval.RecommendationId.Should().Be(recommendationId);
        approval.Approver.Should().Be(approver);
        approval.Decision.Should().Be(AiApproval.Approved);
        approval.Reason.Should().Be("Margin checked.");
    }

    [Fact]
    public void AiApproval_Create_Rejected_Succeeds()
    {
        var approval = AiApproval.Create(Guid.NewGuid(), Guid.NewGuid(), "REJECTED", null).Value!;

        approval.Decision.Should().Be(AiApproval.Rejected);
        approval.Reason.Should().BeNull();
    }

    [Fact]
    public void AiApproval_Create_EmptyRecommendationId_Fails()
    {
        AiApproval.Create(Guid.Empty, Guid.NewGuid(), "APPROVED", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AiApproval_Create_EmptyApprover_Fails()
    {
        AiApproval.Create(Guid.NewGuid(), Guid.Empty, "APPROVED", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AiApproval_Create_InvalidDecision_Fails()
    {
        AiApproval.Create(Guid.NewGuid(), Guid.NewGuid(), "PENDING", null).IsFailure.Should().BeTrue();
        AiApproval.Create(Guid.NewGuid(), Guid.NewGuid(), "", null).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AiApproval_Create_BlankReason_BecomesNull()
    {
        var approval = AiApproval.Create(Guid.NewGuid(), Guid.NewGuid(), "APPROVED", "   ").Value!;

        approval.Reason.Should().BeNull();
    }

    // ------------------------------------------------------------------
    // AuditEvent.
    // ------------------------------------------------------------------

    [Fact]
    public void AuditEvent_Create_Succeeds()
    {
        var actorId = Guid.NewGuid();
        var entityId = Guid.NewGuid();

        var result = AuditEvent.Create(actorId, "CASE_CLOSED", "ExceptionCase", entityId,
            "{\"status\":\"RESOLVED\"}", "{\"status\":\"CLOSED\"}");

        result.IsSuccess.Should().BeTrue();
        var auditEvent = result.Value!;
        auditEvent.Id.Should().NotBe(Guid.Empty);
        auditEvent.ActorId.Should().Be(actorId);
        auditEvent.Action.Should().Be("CASE_CLOSED");
        auditEvent.EntityType.Should().Be("ExceptionCase");
        auditEvent.EntityId.Should().Be(entityId);
        auditEvent.BeforePayload.Should().Be("{\"status\":\"RESOLVED\"}");
        auditEvent.AfterPayload.Should().Be("{\"status\":\"CLOSED\"}");
    }

    [Fact]
    public void AuditEvent_Create_WithoutPayloads_Succeeds()
    {
        var result = AuditEvent.Create(Guid.NewGuid(), "LOGIN", "User", Guid.NewGuid(), null, null);

        result.IsSuccess.Should().BeTrue();
        result.Value!.BeforePayload.Should().BeNull();
        result.Value!.AfterPayload.Should().BeNull();
    }

    [Fact]
    public void AuditEvent_Create_EmptyActorId_Fails()
    {
        AuditEvent.Create(Guid.Empty, "CASE_CLOSED", "ExceptionCase", Guid.NewGuid(), null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AuditEvent_Create_EmptyAction_Fails()
    {
        AuditEvent.Create(Guid.NewGuid(), "", "ExceptionCase", Guid.NewGuid(), null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AuditEvent_Create_EmptyEntityType_Fails()
    {
        AuditEvent.Create(Guid.NewGuid(), "CASE_CLOSED", "", Guid.NewGuid(), null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AuditEvent_Create_EmptyEntityId_Fails()
    {
        AuditEvent.Create(Guid.NewGuid(), "CASE_CLOSED", "ExceptionCase", Guid.Empty, null, null)
            .IsFailure.Should().BeTrue();
    }

    [Fact]
    public void AuditEvent_Create_TwoEvents_HaveDistinctIds()
    {
        var first = AuditEvent.Create(Guid.NewGuid(), "A", "T", Guid.NewGuid(), null, null).Value!;
        var second = AuditEvent.Create(Guid.NewGuid(), "A", "T", Guid.NewGuid(), null, null).Value!;

        first.Id.Should().NotBe(second.Id);
    }
}
