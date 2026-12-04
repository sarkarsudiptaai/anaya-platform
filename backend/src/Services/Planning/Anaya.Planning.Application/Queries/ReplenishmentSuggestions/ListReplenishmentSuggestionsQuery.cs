using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.ReplenishmentSuggestions;

/// <summary>
/// Paged replenishment-suggestion list, filterable by SKU, store and status.
/// </summary>
public sealed record ListReplenishmentSuggestionsQuery(PaginationParams Paging,
    Guid? SkuId, Guid? StoreId, string? Status)
    : IQuery<PagedResult<ReplenishmentSuggestionResponse>>;

public sealed class ListReplenishmentSuggestionsQueryValidator
    : AbstractValidator<ListReplenishmentSuggestionsQuery>
{
    public ListReplenishmentSuggestionsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.ReplenishmentSuggestion.Pending
                or Domain.ReplenishmentSuggestion.Approved
                or Domain.ReplenishmentSuggestion.Rejected
                or Domain.ReplenishmentSuggestion.Ordered)
            .WithMessage("Status must be PENDING, APPROVED, REJECTED or ORDERED.");
    }
}

public sealed class ListReplenishmentSuggestionsQueryHandler
    : IRequestHandler<ListReplenishmentSuggestionsQuery,
        Result<PagedResult<ReplenishmentSuggestionResponse>>>
{
    private readonly IReplenishmentSuggestionRepository _suggestions;

    public ListReplenishmentSuggestionsQueryHandler(
        IReplenishmentSuggestionRepository suggestions)
    {
        _suggestions = suggestions;
    }

    public async Task<Result<PagedResult<ReplenishmentSuggestionResponse>>> Handle(
        ListReplenishmentSuggestionsQuery query, CancellationToken ct)
    {
        var page = await _suggestions.ListAsync(s =>
            (query.SkuId == null || s.SkuId == query.SkuId)
            && (query.StoreId == null || s.StoreId == query.StoreId)
            && (query.Status == null || s.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<ReplenishmentSuggestionResponse>>.Success(
            new PagedResult<ReplenishmentSuggestionResponse>(
                page.Items.Select(ReplenishmentSuggestionResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
