using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Batches;

/// <summary>
/// Deletes a batch. Guarded: a batch referenced by any ledger row returns 409
/// — the ledger is append-only and a batch that stock moved in or out of must
/// stay traceable. Expire, recall or dispose the batch instead.
/// </summary>
public sealed record DeleteBatchCommand(Guid BatchId) : ICommand;

public sealed class DeleteBatchCommandValidator : AbstractValidator<DeleteBatchCommand>
{
    public DeleteBatchCommandValidator()
    {
        RuleFor(x => x.BatchId).NotEmpty();
    }
}

public sealed class DeleteBatchCommandHandler : IRequestHandler<DeleteBatchCommand, Result>
{
    private readonly IBatchRepository _batches;
    private readonly IInventoryLedgerRepository _ledger;
    private readonly IUnitOfWork _uow;

    public DeleteBatchCommandHandler(IBatchRepository batches, IInventoryLedgerRepository ledger,
        IUnitOfWork uow)
    {
        _batches = batches;
        _ledger = ledger;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteBatchCommand cmd, CancellationToken ct)
    {
        var batch = await _batches.GetByIdAsync(cmd.BatchId, ct);
        if (batch is null)
        {
            return Result.Failure(Errors.NotFound("Batch"));
        }

        if (await _ledger.ExistsAsync(l => l.BatchId == cmd.BatchId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "Batch cannot be deleted: stock has moved in or out of it. Expire, recall or dispose it instead."));
        }

        _batches.Remove(batch);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
