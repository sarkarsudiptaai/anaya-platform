using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Batches;

/// <summary>
/// Moves a batch out of ACTIVE into an end state (EXPIRED, RECALLED or
/// DISPOSED). End states are terminal — a batch never comes back.
/// </summary>
public sealed record UpdateBatchStatusCommand(Guid BatchId, UpdateBatchStatusRequest Request)
    : ICommand<BatchResponse>;

public sealed class UpdateBatchStatusCommandValidator : AbstractValidator<UpdateBatchStatusCommand>
{
    public UpdateBatchStatusCommandValidator()
    {
        RuleFor(x => x.BatchId).NotEmpty();
        RuleFor(x => x.Request.Status).Must(s => s is Domain.Batch.Expired
                or Domain.Batch.Recalled or Domain.Batch.Disposed)
            .WithMessage("Batch status can only move to EXPIRED, RECALLED or DISPOSED.");
    }
}

public sealed class UpdateBatchStatusCommandHandler : IRequestHandler<UpdateBatchStatusCommand, Result<BatchResponse>>
{
    private readonly IBatchRepository _batches;
    private readonly IUnitOfWork _uow;
    private readonly IBatchBalanceRepository? _batchBalances;
    private readonly IStockBalanceRepository? _balances;

    public UpdateBatchStatusCommandHandler(IBatchRepository batches, IUnitOfWork uow,
        IBatchBalanceRepository? batchBalances = null, IStockBalanceRepository? balances = null)
    {
        _batches = batches;
        _uow = uow;
        _batchBalances = batchBalances;
        _balances = balances;
    }

    public async Task<Result<BatchResponse>> Handle(UpdateBatchStatusCommand cmd, CancellationToken ct)
    {
        var batch = await _batches.GetByIdAsync(cmd.BatchId, ct);
        if (batch is null)
        {
            return Result<BatchResponse>.Failure(Errors.NotFound("Batch"));
        }

        var marked = batch.MarkStatus(cmd.Request.Status);
        if (marked.IsFailure)
        {
            return Result<BatchResponse>.Failure(marked.Error!);
        }

        // S-E8.3 recall/expiry propagation: every available batch unit at every
        // store moves to quarantine (batch balance + store balance bucket), so
        // ATP drops everywhere immediately. DISPOSED is a record-only end state.
        if (cmd.Request.Status is Domain.Batch.Recalled or Domain.Batch.Expired
            && _batchBalances is not null && _balances is not null)
        {
            var page = 1;
            while (true)
            {
                var rows = await _batchBalances.ListAsync(b => b.BatchId == batch.Id,
                    new PaginationParams(page, 100), ct);
                foreach (var row in rows.Items)
                {
                    var held = row.QuarantineAllAvailable();
                    if (held <= 0) continue;
                    var balance = await _balances.GetBySkuStoreAsync(row.SkuId, row.StoreId, ct);
                    // Quarantine() guards against available; batch qty is part of
                    // physical, but holds may already cover some — cap at available.
                    var cap = Math.Min(held, balance?.Available() ?? 0m);
                    if (balance is not null && cap > 0) balance.Quarantine(cap);
                }
                if (rows.Items.Count == 0 || page * 100 >= rows.Total) break;
                page++;
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result<BatchResponse>.Success(BatchResponse.From(batch));
    }
}
