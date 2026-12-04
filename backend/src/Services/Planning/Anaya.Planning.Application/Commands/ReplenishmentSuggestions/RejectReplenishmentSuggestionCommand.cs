using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.ReplenishmentSuggestions;

/// <summary>
/// A person rejects a PENDING suggestion (PENDING → REJECTED). Emits
/// <c>ReplenishmentRejected</c>.
/// </summary>
public sealed record RejectReplenishmentSuggestionCommand(Guid ReplenishmentSuggestionId)
    : ICommand<ReplenishmentSuggestionResponse>;

public sealed class RejectReplenishmentSuggestionCommandValidator
    : AbstractValidator<RejectReplenishmentSuggestionCommand>
{
    public RejectReplenishmentSuggestionCommandValidator()
    {
        RuleFor(x => x.ReplenishmentSuggestionId).NotEmpty();
    }
}

public sealed class RejectReplenishmentSuggestionCommandHandler
    : IRequestHandler<RejectReplenishmentSuggestionCommand,
        Result<ReplenishmentSuggestionResponse>>
{
    private readonly IReplenishmentSuggestionRepository _suggestions;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RejectReplenishmentSuggestionCommandHandler(
        IReplenishmentSuggestionRepository suggestions, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _suggestions = suggestions;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReplenishmentSuggestionResponse>> Handle(
        RejectReplenishmentSuggestionCommand cmd, CancellationToken ct)
    {
        var suggestion = await _suggestions.GetByIdAsync(
            cmd.ReplenishmentSuggestionId, ct);
        if (suggestion is null)
        {
            return Result<ReplenishmentSuggestionResponse>.Failure(
                Errors.NotFound("ReplenishmentSuggestion"));
        }

        var rejected = suggestion.Reject();
        if (rejected.IsFailure)
        {
            return Result<ReplenishmentSuggestionResponse>.Failure(rejected.Error!);
        }

        await _outbox.AddAsync("ReplenishmentSuggestion", suggestion.Id,
            nameof(ReplenishmentRejected),
            new ReplenishmentRejected(_tenant.TenantId, suggestion.Id,
                suggestion.SkuId, suggestion.StoreId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReplenishmentSuggestionResponse>.Success(
            ReplenishmentSuggestionResponse.From(suggestion));
    }
}
