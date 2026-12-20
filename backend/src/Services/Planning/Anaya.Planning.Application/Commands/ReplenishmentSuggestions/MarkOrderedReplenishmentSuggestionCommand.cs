using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.ReplenishmentSuggestions;

/// <summary>
/// Records that the follow-on purchase order was created for an APPROVED
/// suggestion (APPROVED → ORDERED). The suggestion itself never orders
/// stock — this only records that ordering happened elsewhere. Emits
/// <c>ReplenishmentOrdered</c>.
/// </summary>
public sealed record MarkOrderedReplenishmentSuggestionCommand(Guid ReplenishmentSuggestionId, Guid? LinkedDocumentId = null)
    : ICommand<ReplenishmentSuggestionResponse>;

public sealed class MarkOrderedReplenishmentSuggestionCommandValidator
    : AbstractValidator<MarkOrderedReplenishmentSuggestionCommand>
{
    public MarkOrderedReplenishmentSuggestionCommandValidator()
    {
        RuleFor(x => x.ReplenishmentSuggestionId).NotEmpty();
    }
}

public sealed class MarkOrderedReplenishmentSuggestionCommandHandler
    : IRequestHandler<MarkOrderedReplenishmentSuggestionCommand,
        Result<ReplenishmentSuggestionResponse>>
{
    private readonly IReplenishmentSuggestionRepository _suggestions;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public MarkOrderedReplenishmentSuggestionCommandHandler(
        IReplenishmentSuggestionRepository suggestions, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _suggestions = suggestions;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReplenishmentSuggestionResponse>> Handle(
        MarkOrderedReplenishmentSuggestionCommand cmd, CancellationToken ct)
    {
        var suggestion = await _suggestions.GetByIdAsync(
            cmd.ReplenishmentSuggestionId, ct);
        if (suggestion is null)
        {
            return Result<ReplenishmentSuggestionResponse>.Failure(
                Errors.NotFound("ReplenishmentSuggestion"));
        }

        var ordered = suggestion.MarkOrdered(cmd.LinkedDocumentId);
        if (ordered.IsFailure)
        {
            return Result<ReplenishmentSuggestionResponse>.Failure(ordered.Error!);
        }

        await _outbox.AddAsync("ReplenishmentSuggestion", suggestion.Id,
            nameof(ReplenishmentOrdered),
            new ReplenishmentOrdered(_tenant.TenantId, suggestion.Id,
                suggestion.SkuId, suggestion.StoreId, suggestion.SuggestedQty,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReplenishmentSuggestionResponse>.Success(
            ReplenishmentSuggestionResponse.From(suggestion));
    }
}
