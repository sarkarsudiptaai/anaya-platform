using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Queries.ReplenishmentSuggestions;

public sealed record GetReplenishmentSuggestionByIdQuery(Guid ReplenishmentSuggestionId)
    : IQuery<ReplenishmentSuggestionResponse>;

public sealed class GetReplenishmentSuggestionByIdQueryValidator
    : AbstractValidator<GetReplenishmentSuggestionByIdQuery>
{
    public GetReplenishmentSuggestionByIdQueryValidator()
    {
        RuleFor(x => x.ReplenishmentSuggestionId).NotEmpty();
    }
}

public sealed class GetReplenishmentSuggestionByIdQueryHandler
    : IRequestHandler<GetReplenishmentSuggestionByIdQuery,
        Result<ReplenishmentSuggestionResponse>>
{
    private readonly IReplenishmentSuggestionRepository _suggestions;

    public GetReplenishmentSuggestionByIdQueryHandler(
        IReplenishmentSuggestionRepository suggestions)
    {
        _suggestions = suggestions;
    }

    public async Task<Result<ReplenishmentSuggestionResponse>> Handle(
        GetReplenishmentSuggestionByIdQuery query, CancellationToken ct)
    {
        var suggestion = await _suggestions.GetByIdAsync(
            query.ReplenishmentSuggestionId, ct);
        if (suggestion is null)
        {
            return Result<ReplenishmentSuggestionResponse>.Failure(
                Errors.NotFound("ReplenishmentSuggestion"));
        }

        return Result<ReplenishmentSuggestionResponse>.Success(
            ReplenishmentSuggestionResponse.From(suggestion));
    }
}
