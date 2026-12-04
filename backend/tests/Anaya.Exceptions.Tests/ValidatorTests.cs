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
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.Exceptions.Tests;

/// <summary>
/// One valid + one invalid case per validator (17 commands + 12 queries =
/// 29). Validators mirror the domain invariants and the DDL CHECK values;
/// uniqueness and state are checked in handlers, never here. Nested rules
/// report PropertyName as Request.&lt;field&gt; — the "Request." prefix is
/// asserted wherever a *Request record is involved, because the Api's 400
/// responses surface these names to clients. Paging rules report
/// "Paging.Page" / "Paging.PageSize".
/// </summary>
public sealed class ValidatorTests
{
    private static void Valid<T>(IValidator<T> validator, T instance) =>
        validator.Validate(instance).IsValid.Should().BeTrue();

    private static void Invalid<T>(IValidator<T> validator, T instance, string propertyName) =>
        validator.Validate(instance).Errors.Should()
            .Contain(e => e.PropertyName == propertyName);

    private static CreateAnomalyEventRequest ValidAnomalyRequest() =>
        new("A01", "POS_SALE", Guid.NewGuid(), "HIGH", "{}");

    private static CreateExceptionCaseRequest ValidCaseRequest() =>
        new("CASE-1", "ANOMALY", Guid.NewGuid(), "Refund fraud suspected", null);

    private static CreateAiRecommendationRequest ValidRecommendationRequest() =>
        new("PRICE", Guid.NewGuid(), "{}", 87.5m);

    private static RecordAuditEventRequest ValidAuditRequest() =>
        new(Guid.NewGuid(), "CASE_CLOSED", "ExceptionCase", Guid.NewGuid(), null, null);

    // ------------------------------------------------------------------
    // Anomaly event commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateAnomalyEventValidator_Valid_Passes_InvalidSeverity_Fails()
    {
        var validator = new CreateAnomalyEventCommandValidator();
        Valid(validator, new CreateAnomalyEventCommand(ValidAnomalyRequest()));
        Invalid(validator,
            new CreateAnomalyEventCommand(ValidAnomalyRequest() with { Severity = "URGENT" }),
            "Request.Severity");
        Invalid(validator,
            new CreateAnomalyEventCommand(ValidAnomalyRequest() with { RuleCode = "" }),
            "Request.RuleCode");
    }

    [Fact]
    public void StartInvestigationAnomalyEventValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new StartInvestigationAnomalyEventCommandValidator();
        Valid(validator, new StartInvestigationAnomalyEventCommand(Guid.NewGuid()));
        Invalid(validator, new StartInvestigationAnomalyEventCommand(Guid.Empty),
            "AnomalyEventId");
    }

    [Fact]
    public void ResolveAnomalyEventValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new ResolveAnomalyEventCommandValidator();
        Valid(validator, new ResolveAnomalyEventCommand(Guid.NewGuid()));
        Invalid(validator, new ResolveAnomalyEventCommand(Guid.Empty), "AnomalyEventId");
    }

    [Fact]
    public void DismissAnomalyEventValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new DismissAnomalyEventCommandValidator();
        Valid(validator, new DismissAnomalyEventCommand(Guid.NewGuid()));
        Invalid(validator, new DismissAnomalyEventCommand(Guid.Empty), "AnomalyEventId");
    }

    // ------------------------------------------------------------------
    // Exception case commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateExceptionCaseValidator_Valid_Passes_EmptyAssignedTo_Fails()
    {
        var validator = new CreateExceptionCaseCommandValidator();
        Valid(validator, new CreateExceptionCaseCommand(ValidCaseRequest()));
        Invalid(validator,
            new CreateExceptionCaseCommand(ValidCaseRequest() with { AssignedTo = Guid.Empty }),
            "Request.AssignedTo");
        Invalid(validator,
            new CreateExceptionCaseCommand(ValidCaseRequest() with { CaseNumber = "" }),
            "Request.CaseNumber");
    }

    [Fact]
    public void UpdateExceptionCaseValidator_Valid_Passes_EmptyTitle_Fails()
    {
        var validator = new UpdateExceptionCaseCommandValidator();
        Valid(validator, new UpdateExceptionCaseCommand(Guid.NewGuid(),
            new UpdateExceptionCaseRequest("New title")));
        Invalid(validator, new UpdateExceptionCaseCommand(Guid.NewGuid(),
            new UpdateExceptionCaseRequest("")), "Request.Title");
        Invalid(validator, new UpdateExceptionCaseCommand(Guid.Empty,
            new UpdateExceptionCaseRequest("New title")), "ExceptionCaseId");
    }

    [Fact]
    public void AssignExceptionCaseValidator_Valid_Passes_EmptyAssignee_Fails()
    {
        var validator = new AssignExceptionCaseCommandValidator();
        Valid(validator, new AssignExceptionCaseCommand(Guid.NewGuid(),
            new AssignExceptionCaseRequest(Guid.NewGuid())));
        Invalid(validator, new AssignExceptionCaseCommand(Guid.NewGuid(),
            new AssignExceptionCaseRequest(Guid.Empty)), "Request.AssignedTo");
    }

    [Fact]
    public void StartInvestigationExceptionCaseValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new StartInvestigationExceptionCaseCommandValidator();
        Valid(validator, new StartInvestigationExceptionCaseCommand(Guid.NewGuid()));
        Invalid(validator, new StartInvestigationExceptionCaseCommand(Guid.Empty),
            "ExceptionCaseId");
    }

    [Fact]
    public void ResolveExceptionCaseValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new ResolveExceptionCaseCommandValidator();
        Valid(validator, new ResolveExceptionCaseCommand(Guid.NewGuid()));
        Invalid(validator, new ResolveExceptionCaseCommand(Guid.Empty), "ExceptionCaseId");
    }

    [Fact]
    public void CloseExceptionCaseValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new CloseExceptionCaseCommandValidator();
        Valid(validator, new CloseExceptionCaseCommand(Guid.NewGuid()));
        Invalid(validator, new CloseExceptionCaseCommand(Guid.Empty), "ExceptionCaseId");
    }

    [Fact]
    public void DeleteExceptionCaseValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new DeleteExceptionCaseCommandValidator();
        Valid(validator, new DeleteExceptionCaseCommand(Guid.NewGuid()));
        Invalid(validator, new DeleteExceptionCaseCommand(Guid.Empty), "ExceptionCaseId");
    }

    // ------------------------------------------------------------------
    // Case note commands.
    // ------------------------------------------------------------------

    [Fact]
    public void AddCaseNoteValidator_Valid_Passes_EmptyNote_Fails()
    {
        var validator = new AddCaseNoteCommandValidator();
        Valid(validator, new AddCaseNoteCommand(new AddCaseNoteRequest(
            Guid.NewGuid(), Guid.NewGuid(), "Checked the till tape.")));
        Invalid(validator, new AddCaseNoteCommand(new AddCaseNoteRequest(
            Guid.NewGuid(), Guid.NewGuid(), "")), "Request.Note");
        Invalid(validator, new AddCaseNoteCommand(new AddCaseNoteRequest(
            Guid.Empty, Guid.NewGuid(), "Note")), "Request.CaseId");
    }

    // ------------------------------------------------------------------
    // AI recommendation commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateAiRecommendationValidator_Valid_Passes_ConfidenceOutOfRange_Fails()
    {
        var validator = new CreateAiRecommendationCommandValidator();
        Valid(validator, new CreateAiRecommendationCommand(ValidRecommendationRequest()));
        Invalid(validator,
            new CreateAiRecommendationCommand(ValidRecommendationRequest() with { Confidence = 101m }),
            "Request.Confidence");
        Invalid(validator,
            new CreateAiRecommendationCommand(ValidRecommendationRequest() with { RecommendationType = "" }),
            "Request.RecommendationType");
    }

    [Fact]
    public void ApproveAiRecommendationValidator_Valid_Passes_EmptyApprover_Fails()
    {
        var validator = new ApproveAiRecommendationCommandValidator();
        Valid(validator, new ApproveAiRecommendationCommand(Guid.NewGuid(), Guid.NewGuid(), null));
        Invalid(validator, new ApproveAiRecommendationCommand(Guid.NewGuid(), Guid.Empty, null),
            "Approver");
        Invalid(validator, new ApproveAiRecommendationCommand(Guid.Empty, Guid.NewGuid(), null),
            "AiRecommendationId");
    }

    [Fact]
    public void RejectAiRecommendationValidator_Valid_Passes_EmptyApprover_Fails()
    {
        var validator = new RejectAiRecommendationCommandValidator();
        Valid(validator, new RejectAiRecommendationCommand(Guid.NewGuid(), Guid.NewGuid(), "Too risky."));
        Invalid(validator, new RejectAiRecommendationCommand(Guid.NewGuid(), Guid.Empty, null),
            "Approver");
    }

    [Fact]
    public void MarkExecutedAiRecommendationValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new MarkExecutedAiRecommendationCommandValidator();
        Valid(validator, new MarkExecutedAiRecommendationCommand(Guid.NewGuid()));
        Invalid(validator, new MarkExecutedAiRecommendationCommand(Guid.Empty),
            "AiRecommendationId");
    }

    // ------------------------------------------------------------------
    // Audit event commands.
    // ------------------------------------------------------------------

    [Fact]
    public void RecordAuditEventValidator_Valid_Passes_EmptyAction_Fails()
    {
        var validator = new RecordAuditEventCommandValidator();
        Valid(validator, new RecordAuditEventCommand(ValidAuditRequest()));
        Invalid(validator,
            new RecordAuditEventCommand(ValidAuditRequest() with { Action = "" }),
            "Request.Action");
        Invalid(validator,
            new RecordAuditEventCommand(ValidAuditRequest() with { ActorId = Guid.Empty }),
            "Request.ActorId");
    }

    // ------------------------------------------------------------------
    // Anomaly event queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetAnomalyEventByIdQueryValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetAnomalyEventByIdQueryValidator();
        Valid(validator, new GetAnomalyEventByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetAnomalyEventByIdQuery(Guid.Empty), "AnomalyEventId");
    }

    [Fact]
    public void ListAnomalyEventsQueryValidator_Valid_Passes_InvalidStatus_Fails()
    {
        var validator = new ListAnomalyEventsQueryValidator();
        Valid(validator, new ListAnomalyEventsQuery(
            new PaginationParams(1, 20), null, null, null, null, null));
        Invalid(validator, new ListAnomalyEventsQuery(
            new PaginationParams(1, 20), null, null, null, null, "PENDING"), "Status");
        Invalid(validator, new ListAnomalyEventsQuery(
            new PaginationParams(0, 20), null, null, null, null, null), "Paging.Page");
    }

    // ------------------------------------------------------------------
    // Exception case queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetExceptionCaseByIdQueryValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetExceptionCaseByIdQueryValidator();
        Valid(validator, new GetExceptionCaseByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetExceptionCaseByIdQuery(Guid.Empty), "ExceptionCaseId");
    }

    [Fact]
    public void ListExceptionCasesQueryValidator_Valid_Passes_InvalidStatus_Fails()
    {
        var validator = new ListExceptionCasesQueryValidator();
        Valid(validator, new ListExceptionCasesQuery(
            new PaginationParams(1, 20), null, null, null, null));
        Invalid(validator, new ListExceptionCasesQuery(
            new PaginationParams(1, 20), null, null, "PENDING", null), "Status");
        Invalid(validator, new ListExceptionCasesQuery(
            new PaginationParams(1, 101), null, null, null, null), "Paging.PageSize");
    }

    // ------------------------------------------------------------------
    // Case note queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetCaseNoteByIdQueryValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetCaseNoteByIdQueryValidator();
        Valid(validator, new GetCaseNoteByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetCaseNoteByIdQuery(Guid.Empty), "CaseNoteId");
    }

    [Fact]
    public void ListCaseNotesQueryValidator_Valid_Passes_EmptyCaseId_Fails()
    {
        var validator = new ListCaseNotesQueryValidator();
        Valid(validator, new ListCaseNotesQuery(new PaginationParams(1, 20), Guid.NewGuid()));
        Invalid(validator, new ListCaseNotesQuery(new PaginationParams(1, 20), Guid.Empty),
            "CaseId");
    }

    // ------------------------------------------------------------------
    // AI recommendation queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetAiRecommendationByIdQueryValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetAiRecommendationByIdQueryValidator();
        Valid(validator, new GetAiRecommendationByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetAiRecommendationByIdQuery(Guid.Empty), "AiRecommendationId");
    }

    [Fact]
    public void ListAiRecommendationsQueryValidator_Valid_Passes_InvalidType_Fails()
    {
        var validator = new ListAiRecommendationsQueryValidator();
        Valid(validator, new ListAiRecommendationsQuery(
            new PaginationParams(1, 20), null, null, null));
        Invalid(validator, new ListAiRecommendationsQuery(
            new PaginationParams(1, 20), "LOYALTY", null, null), "RecommendationType");
        Invalid(validator, new ListAiRecommendationsQuery(
            new PaginationParams(1, 20), null, null, "DRAFT"), "Status");
    }

    // ------------------------------------------------------------------
    // AI approval queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetAiApprovalByIdQueryValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetAiApprovalByIdQueryValidator();
        Valid(validator, new GetAiApprovalByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetAiApprovalByIdQuery(Guid.Empty), "AiApprovalId");
    }

    [Fact]
    public void ListAiApprovalsQueryValidator_Valid_Passes_InvalidDecision_Fails()
    {
        var validator = new ListAiApprovalsQueryValidator();
        Valid(validator, new ListAiApprovalsQuery(
            new PaginationParams(1, 20), null, null, null));
        Invalid(validator, new ListAiApprovalsQuery(
            new PaginationParams(1, 20), null, null, "PENDING"), "Decision");
    }

    // ------------------------------------------------------------------
    // Audit event queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetAuditEventByIdQueryValidator_Valid_Passes_EmptyId_Fails()
    {
        var validator = new GetAuditEventByIdQueryValidator();
        Valid(validator, new GetAuditEventByIdQuery(Guid.NewGuid()));
        Invalid(validator, new GetAuditEventByIdQuery(Guid.Empty), "AuditEventId");
    }

    [Fact]
    public void ListAuditEventsQueryValidator_Valid_Passes_InvalidPageSize_Fails()
    {
        var validator = new ListAuditEventsQueryValidator();
        Valid(validator, new ListAuditEventsQuery(
            new PaginationParams(1, 20), null, null, null, null));
        Invalid(validator, new ListAuditEventsQuery(
            new PaginationParams(1, 0), null, null, null, null), "Paging.PageSize");
    }
}
