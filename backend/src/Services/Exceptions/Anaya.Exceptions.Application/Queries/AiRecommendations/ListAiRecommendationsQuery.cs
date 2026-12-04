using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.AiRecommendations;

/// <summary>
/// Paged recommendation list, filterable by type, entity id and status.
/// </summary>
public sealed record ListAiRecommendationsQuery(PaginationParams Paging,
    string? RecommendationType, Guid? EntityId, string? Status)
    : IQuery<PagedResult<AiRecommendationResponse>>;

public sealed class ListAiRecommendationsQueryValidator
    : AbstractValidator<ListAiRecommendationsQuery>
{
    public ListAiRecommendationsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.RecommendationType).Must(t => t is null
                or Domain.AiRecommendation.Stock or Domain.AiRecommendation.Price
                or Domain.AiRecommendation.Payment or Domain.AiRecommendation.Finance)
            .WithMessage("RecommendationType must be STOCK, PRICE, PAYMENT or FINANCE.");
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.AiRecommendation.Pending or Domain.AiRecommendation.Approved
                or Domain.AiRecommendation.Rejected or Domain.AiRecommendation.Executed)
            .WithMessage("Status must be PENDING, APPROVED, REJECTED or EXECUTED.");
    }
}

public sealed class ListAiRecommendationsQueryHandler
    : IRequestHandler<ListAiRecommendationsQuery,
        Result<PagedResult<AiRecommendationResponse>>>
{
    private readonly IAiRecommendationRepository _recommendations;

    public ListAiRecommendationsQueryHandler(
        IAiRecommendationRepository recommendations)
    {
        _recommendations = recommendations;
    }

    public async Task<Result<PagedResult<AiRecommendationResponse>>> Handle(
        ListAiRecommendationsQuery query, CancellationToken ct)
    {
        var page = await _recommendations.ListAsync(r =>
            (query.RecommendationType == null
                || r.RecommendationType == query.RecommendationType)
            && (query.EntityId == null || r.EntityId == query.EntityId)
            && (query.Status == null || r.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<AiRecommendationResponse>>.Success(
            new PagedResult<AiRecommendationResponse>(
                page.Items.Select(AiRecommendationResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
