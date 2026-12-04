using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Planning.Application.Commands.Assortments;

/// <summary>
/// Deletes an assortment record. A LISTED assortment is a live listing
/// and is never deleted outright — delist it first — 409.
/// </summary>
public sealed record DeleteAssortmentCommand(Guid AssortmentId) : ICommand;

public sealed class DeleteAssortmentCommandValidator : AbstractValidator<DeleteAssortmentCommand>
{
    public DeleteAssortmentCommandValidator()
    {
        RuleFor(x => x.AssortmentId).NotEmpty();
    }
}

public sealed class DeleteAssortmentCommandHandler
    : IRequestHandler<DeleteAssortmentCommand, Result>
{
    private readonly IAssortmentRepository _assortments;
    private readonly IUnitOfWork _uow;

    public DeleteAssortmentCommandHandler(IAssortmentRepository assortments,
        IUnitOfWork uow)
    {
        _assortments = assortments;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteAssortmentCommand cmd, CancellationToken ct)
    {
        var assortment = await _assortments.GetByIdAsync(cmd.AssortmentId, ct);
        if (assortment is null)
        {
            return Result.Failure(Errors.NotFound("Assortment"));
        }

        if (assortment.Status != Domain.Assortment.Delisted)
        {
            return Result.Failure(Errors.Conflict(
                "Only a DELISTED assortment can be deleted."));
        }

        _assortments.Remove(assortment);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
