using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.AiRecommendations;

/// <summary>
/// A person rejects a PENDING recommendation (PENDING → REJECTED). The
/// rejector's id travels in the command (from the JWT sub claim, the
/// Procurement approver pattern) and the decision is written as an
/// <c>AiApproval</c> row in the same unit of work as the status change.
/// A rejected recommendation never takes effect. Emits
/// <c>AiRecommendationRejected</c>.
/// </summary>
public sealed record RejectAiRecommendationCommand(
    Guid AiRecommendationId, Guid Approver, string? Reason)
    : ICommand<AiRecommendationResponse>;

public sealed class RejectAiRecommendationCommandValidator
    : AbstractValidator<RejectAiRecommendationCommand>
{
    public RejectAiRecommendationCommandValidator()
    {
        RuleFor(x => x.AiRecommendationId).NotEmpty();
        RuleFor(x => x.Approver).NotEmpty();
        RuleFor(x => x.Reason).MaximumLength(1000);
    }
}

public sealed class RejectAiRecommendationCommandHandler
    : IRequestHandler<RejectAiRecommendationCommand,
        Result<AiRecommendationResponse>>
{
    private readonly IAiRecommendationRepository _recommendations;
    private readonly IAiApprovalRepository _approvals;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RejectAiRecommendationCommandHandler(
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
        RejectAiRecommendationCommand cmd, CancellationToken ct)
    {
        var recommendation = await _recommendations.GetByIdAsync(
            cmd.AiRecommendationId, ct);
        if (recommendation is null)
        {
            return Result<AiRecommendationResponse>.Failure(
                Errors.NotFound("AiRecommendation"));
        }

        var rejected = recommendation.Reject();
        if (rejected.IsFailure)
        {
            return Result<AiRecommendationResponse>.Failure(rejected.Error!);
        }

        var decision = Domain.AiApproval.Create(recommendation.Id, cmd.Approver,
            Domain.AiApproval.Rejected, cmd.Reason);
        if (decision.IsFailure)
        {
            return Result<AiRecommendationResponse>.Failure(decision.Error!);
        }

        _approvals.Add(decision.Value!);

        await _outbox.AddAsync("AiRecommendation", recommendation.Id,
            nameof(AiRecommendationRejected),
            new AiRecommendationRejected(_tenant.TenantId, recommendation.Id,
                recommendation.RecommendationType, recommendation.EntityId,
                cmd.Approver, cmd.Reason, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<AiRecommendationResponse>.Success(
            AiRecommendationResponse.From(recommendation));
    }
}
