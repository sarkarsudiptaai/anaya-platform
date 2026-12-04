using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.ReplenishmentSuggestions;

/// <summary>
/// Deletes a PENDING suggestion. A suggestion that was approved, rejected
/// or ordered is a decision record and is never deleted — 409.
/// </summary>
public sealed record DeleteReplenishmentSuggestionCommand(Guid ReplenishmentSuggestionId)
    : ICommand;

public sealed class DeleteReplenishmentSuggestionCommandValidator
    : AbstractValidator<DeleteReplenishmentSuggestionCommand>
{
    public DeleteReplenishmentSuggestionCommandValidator()
    {
        RuleFor(x => x.ReplenishmentSuggestionId).NotEmpty();
    }
}

public sealed class DeleteReplenishmentSuggestionCommandHandler
    : IRequestHandler<DeleteReplenishmentSuggestionCommand, Result>
{
    private readonly IReplenishmentSuggestionRepository _suggestions;
    private readonly IUnitOfWork _uow;

    public DeleteReplenishmentSuggestionCommandHandler(
        IReplenishmentSuggestionRepository suggestions, IUnitOfWork uow)
    {
        _suggestions = suggestions;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteReplenishmentSuggestionCommand cmd,
        CancellationToken ct)
    {
        var suggestion = await _suggestions.GetByIdAsync(
            cmd.ReplenishmentSuggestionId, ct);
        if (suggestion is null)
        {
            return Result.Failure(Errors.NotFound("ReplenishmentSuggestion"));
        }

        if (suggestion.Status != Domain.ReplenishmentSuggestion.Pending)
        {
            return Result.Failure(Errors.Conflict(
                "Only a PENDING suggestion can be deleted."));
        }

        _suggestions.Remove(suggestion);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
