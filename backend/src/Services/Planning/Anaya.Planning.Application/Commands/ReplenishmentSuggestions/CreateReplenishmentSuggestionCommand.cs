using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.ReplenishmentSuggestions;

/// <summary>
/// Records a replenishment suggestion for one SKU at one store. The DDL
/// records the suggestion — it does not state how one is derived, so no
/// replenishment algorithm is invented here. Emits
/// <c>ReplenishmentSuggested</c>.
/// </summary>
public sealed record CreateReplenishmentSuggestionCommand(
    CreateReplenishmentSuggestionRequest Request)
    : ICommand<ReplenishmentSuggestionResponse>;

public sealed class CreateReplenishmentSuggestionCommandValidator
    : AbstractValidator<CreateReplenishmentSuggestionCommand>
{
    public CreateReplenishmentSuggestionCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.SuggestedQty).GreaterThan(0);
    }
}

public sealed class CreateReplenishmentSuggestionCommandHandler
    : IRequestHandler<CreateReplenishmentSuggestionCommand,
        Result<ReplenishmentSuggestionResponse>>
{
    private readonly IReplenishmentSuggestionRepository _suggestions;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateReplenishmentSuggestionCommandHandler(
        IReplenishmentSuggestionRepository suggestions, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _suggestions = suggestions;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReplenishmentSuggestionResponse>> Handle(
        CreateReplenishmentSuggestionCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.ReplenishmentSuggestion.Create(request.SkuId,
            request.StoreId, request.SuggestedQty, request.Reason);
        if (created.IsFailure)
        {
            return Result<ReplenishmentSuggestionResponse>.Failure(created.Error!);
        }

        var suggestion = created.Value!;
        _suggestions.Add(suggestion);

        await _outbox.AddAsync("ReplenishmentSuggestion", suggestion.Id,
            nameof(ReplenishmentSuggested),
            new ReplenishmentSuggested(_tenant.TenantId, suggestion.Id,
                suggestion.SkuId, suggestion.StoreId, suggestion.SuggestedQty,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReplenishmentSuggestionResponse>.Success(
            ReplenishmentSuggestionResponse.From(suggestion));
    }
}
