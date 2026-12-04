using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.AiRecommendations;

/// <summary>
/// Records that the follow-on document for an APPROVED recommendation was
/// created (APPROVED → EXECUTED). Called by the system that created the
/// follow-on document, through this API — this service does not create the
/// follow-on itself and never invents what it is. Emits
/// <c>AiRecommendationExecuted</c>.
/// </summary>
public sealed record MarkExecutedAiRecommendationCommand(Guid AiRecommendationId)
    : ICommand<AiRecommendationResponse>;

public sealed class MarkExecutedAiRecommendationCommandValidator
    : AbstractValidator<MarkExecutedAiRecommendationCommand>
{
    public MarkExecutedAiRecommendationCommandValidator()
    {
        RuleFor(x => x.AiRecommendationId).NotEmpty();
    }
}

public sealed class MarkExecutedAiRecommendationCommandHandler
    : IRequestHandler<MarkExecutedAiRecommendationCommand,
        Result<AiRecommendationResponse>>
{
    private readonly IAiRecommendationRepository _recommendations;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkExecutedAiRecommendationCommandHandler(
        IAiRecommendationRepository recommendations, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _recommendations = recommendations;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<AiRecommendationResponse>> Handle(
        MarkExecutedAiRecommendationCommand cmd, CancellationToken ct)
    {
        var recommendation = await _recommendations.GetByIdAsync(
            cmd.AiRecommendationId, ct);
        if (recommendation is null)
        {
            return Result<AiRecommendationResponse>.Failure(
                Errors.NotFound("AiRecommendation"));
        }

        var executed = recommendation.MarkExecuted();
        if (executed.IsFailure)
        {
            return Result<AiRecommendationResponse>.Failure(executed.Error!);
        }

        await _outbox.AddAsync("AiRecommendation", recommendation.Id,
            nameof(AiRecommendationExecuted),
            new AiRecommendationExecuted(_tenant.TenantId, recommendation.Id,
                recommendation.RecommendationType, recommendation.EntityId,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<AiRecommendationResponse>.Success(
            AiRecommendationResponse.From(recommendation));
    }
}
