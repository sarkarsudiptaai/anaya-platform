using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.AiRecommendations;

/// <summary>
/// Records an AI recommendation as a proposal (PENDING). Nothing is
/// applied by creating it — a person's approval is required before
/// anything takes effect. Emits <c>AiRecommendationMade</c>.
/// </summary>
public sealed record CreateAiRecommendationCommand(CreateAiRecommendationRequest Request)
    : ICommand<AiRecommendationResponse>;

public sealed class CreateAiRecommendationCommandValidator
    : AbstractValidator<CreateAiRecommendationCommand>
{
    public CreateAiRecommendationCommandValidator()
    {
        RuleFor(x => x.Request.RecommendationType).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.EntityId).NotEmpty();
        RuleFor(x => x.Request.Payload).NotEmpty();
        RuleFor(x => x.Request.Confidence).InclusiveBetween(0m, 100m)
            .When(x => x.Request.Confidence is not null);
    }
}

public sealed class CreateAiRecommendationCommandHandler
    : IRequestHandler<CreateAiRecommendationCommand,
        Result<AiRecommendationResponse>>
{
    private readonly IAiRecommendationRepository _recommendations;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateAiRecommendationCommandHandler(
        IAiRecommendationRepository recommendations, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _recommendations = recommendations;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<AiRecommendationResponse>> Handle(
        CreateAiRecommendationCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.AiRecommendation.Create(request.RecommendationType,
            request.EntityId, request.Payload, request.Confidence);
        if (created.IsFailure)
        {
            return Result<AiRecommendationResponse>.Failure(created.Error!);
        }

        var recommendation = created.Value!;
        _recommendations.Add(recommendation);

        await _outbox.AddAsync("AiRecommendation", recommendation.Id,
            nameof(AiRecommendationMade),
            new AiRecommendationMade(_tenant.TenantId, recommendation.Id,
                recommendation.RecommendationType, recommendation.EntityId,
                recommendation.Confidence, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<AiRecommendationResponse>.Success(
            AiRecommendationResponse.From(recommendation));
    }
}
