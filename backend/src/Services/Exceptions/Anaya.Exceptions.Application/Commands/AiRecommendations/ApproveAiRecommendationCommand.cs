using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.AiRecommendations;

/// <summary>
/// A person approves a PENDING recommendation (PENDING → APPROVED). The
/// approver's id travels in the command (from the JWT sub claim, the
/// Procurement approver pattern) and the decision is written as an
/// <c>AiApproval</c> row in the same unit of work as the status change,
/// so the decision and the recommendation can never disagree. Approval
/// does NOT apply the recommendation — it creates a follow-on document
/// elsewhere. Emits <c>AiRecommendationApproved</c>.
/// </summary>
public sealed record ApproveAiRecommendationCommand(
    Guid AiRecommendationId, Guid Approver, string? Reason)
    : ICommand<AiRecommendationResponse>;

public sealed class ApproveAiRecommendationCommandValidator
    : AbstractValidator<ApproveAiRecommendationCommand>
{
    public ApproveAiRecommendationCommandValidator()
    {
        RuleFor(x => x.AiRecommendationId).NotEmpty();
        RuleFor(x => x.Approver).NotEmpty();
        RuleFor(x => x.Reason).MaximumLength(1000);
    }
}

public sealed class ApproveAiRecommendationCommandHandler
    : IRequestHandler<ApproveAiRecommendationCommand,
        Result<AiRecommendationResponse>>
{
    private readonly IAiRecommendationRepository _recommendations;
    private readonly IAiApprovalRepository _approvals;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ApproveAiRecommendationCommandHandler(
        IAiRecommendationRepository recommendations, IAiApprovalRepository approvals,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _recommendations = recommendations;
        _approvals = approvals;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<AiRecommendationResponse>> Handle(
        ApproveAiRecommendationCommand cmd, CancellationToken ct)
    {
        var recommendation = await _recommendations.GetByIdAsync(
            cmd.AiRecommendationId, ct);
        if (recommendation is null)
        {
            return Result<AiRecommendationResponse>.Failure(
                Errors.NotFound("AiRecommendation"));
        }

        var approved = recommendation.Approve();
        if (approved.IsFailure)
        {
            return Result<AiRecommendationResponse>.Failure(approved.Error!);
        }

        var decision = Domain.AiApproval.Create(recommendation.Id, cmd.Approver,
            Domain.AiApproval.Approved, cmd.Reason);
        if (decision.IsFailure)
        {
            return Result<AiRecommendationResponse>.Failure(decision.Error!);
        }

        _approvals.Add(decision.Value!);

        await _outbox.AddAsync("AiRecommendation", recommendation.Id,
            nameof(AiRecommendationApproved),
            new AiRecommendationApproved(_tenant.TenantId, recommendation.Id,
                recommendation.RecommendationType, recommendation.EntityId,
                cmd.Approver, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<AiRecommendationResponse>.Success(
            AiRecommendationResponse.From(recommendation));
    }
}
