using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.ReplenishmentSuggestions;

/// <summary>
/// A person approves a PENDING suggestion (PENDING → APPROVED). The
/// approver's id travels in the command (from the JWT sub claim, the
/// Procurement approver pattern) and is recorded in <c>ApprovedBy</c>.
/// Approval does not order stock — it creates a follow-on purchase order
/// elsewhere. Emits <c>ReplenishmentApproved</c>.
/// </summary>
public sealed record ApproveReplenishmentSuggestionCommand(
    Guid ReplenishmentSuggestionId, Guid ApprovedBy)
    : ICommand<ReplenishmentSuggestionResponse>;

public sealed class ApproveReplenishmentSuggestionCommandValidator
    : AbstractValidator<ApproveReplenishmentSuggestionCommand>
{
    public ApproveReplenishmentSuggestionCommandValidator()
    {
        RuleFor(x => x.ReplenishmentSuggestionId).NotEmpty();
        RuleFor(x => x.ApprovedBy).NotEmpty();
    }
}

public sealed class ApproveReplenishmentSuggestionCommandHandler
    : IRequestHandler<ApproveReplenishmentSuggestionCommand,
        Result<ReplenishmentSuggestionResponse>>
{
    private readonly IReplenishmentSuggestionRepository _suggestions;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ApproveReplenishmentSuggestionCommandHandler(
        IReplenishmentSuggestionRepository suggestions, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _suggestions = suggestions;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ReplenishmentSuggestionResponse>> Handle(
        ApproveReplenishmentSuggestionCommand cmd, CancellationToken ct)
    {
        var suggestion = await _suggestions.GetByIdAsync(
            cmd.ReplenishmentSuggestionId, ct);
        if (suggestion is null)
        {
            return Result<ReplenishmentSuggestionResponse>.Failure(
                Errors.NotFound("ReplenishmentSuggestion"));
        }

        var approved = suggestion.Approve(cmd.ApprovedBy);
        if (approved.IsFailure)
        {
            return Result<ReplenishmentSuggestionResponse>.Failure(approved.Error!);
        }

        await _outbox.AddAsync("ReplenishmentSuggestion", suggestion.Id,
            nameof(ReplenishmentApproved),
            new ReplenishmentApproved(_tenant.TenantId, suggestion.Id,
                suggestion.SkuId, suggestion.StoreId, suggestion.SuggestedQty,
                suggestion.ApprovedBy!.Value, DateTimeOffset.UtcNow,
                suggestion.SupplierId, suggestion.SourceKind), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ReplenishmentSuggestionResponse>.Success(
            ReplenishmentSuggestionResponse.From(suggestion));
    }
}
