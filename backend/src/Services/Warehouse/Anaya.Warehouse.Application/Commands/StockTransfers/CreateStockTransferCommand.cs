using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Warehouse.Application.Commands.StockTransfers;

/// <summary>
/// Creates a stock transfer document between two stores. The transfer
/// number is globally unique per the DDL — a duplicate returns 409. A
/// repeated IdempotencyKey returns the original transfer instead of creating
/// a second one. No outbox event: a DRAFT transfer is internal until it is
/// dispatched. This service owns the transfer document, NOT the stock
/// movement — Inventory moves the quantities on the dispatch/receipt
/// events (integration pass §8 L12/L13), not on a separate manual call.
/// </summary>
public sealed record CreateStockTransferCommand(CreateStockTransferRequest Request)
    : ICommand<StockTransferResponse>;

public sealed class CreateStockTransferCommandValidator
    : AbstractValidator<CreateStockTransferCommand>
{
    public CreateStockTransferCommandValidator()
    {
        RuleFor(x => x.Request.TransferNumber).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.FromStoreId).NotEmpty();
        RuleFor(x => x.Request.ToStoreId).NotEmpty();
        RuleFor(x => x.Request).Must(r => r.ToStoreId != r.FromStoreId)
            .WithMessage("ToStoreId must differ from FromStoreId.");
        RuleFor(x => x.Request.IdempotencyKey).MaximumLength(100)
            .When(x => x.Request.IdempotencyKey is not null);
    }
}

public sealed class CreateStockTransferCommandHandler
    : IRequestHandler<CreateStockTransferCommand, Result<StockTransferResponse>>
{
    private readonly IStockTransferRepository _transfers;
    private readonly IUnitOfWork _uow;

    public CreateStockTransferCommandHandler(IStockTransferRepository transfers,
        IUnitOfWork uow)
    {
        _transfers = transfers;
        _uow = uow;
    }

    public async Task<Result<StockTransferResponse>> Handle(CreateStockTransferCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            var existing = await _transfers.ListAsync(
                t => t.IdempotencyKey == request.IdempotencyKey,
                new PaginationParams(1, 1), ct);
            if (existing.Items.Count > 0)
            {
                return Result<StockTransferResponse>.SuccessReplay(
                    StockTransferResponse.From(existing.Items[0]));
            }
        }

        if (await _transfers.ExistsAsync(
            t => t.TransferNumber == request.TransferNumber, ct))
        {
            return Result<StockTransferResponse>.Failure(Errors.Conflict(
                $"Stock transfer {request.TransferNumber} already exists."));
        }

        var created = Domain.StockTransfer.Create(request.TransferNumber, request.FromStoreId,
            request.ToStoreId, request.IdempotencyKey);
        if (created.IsFailure)
        {
            return Result<StockTransferResponse>.Failure(created.Error!);
        }

        var transfer = created.Value!;
        _transfers.Add(transfer);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<StockTransferResponse>.Failure(Errors.Conflict(
                $"Stock transfer {request.TransferNumber} already exists."));
        }

        return Result<StockTransferResponse>.Success(StockTransferResponse.From(transfer));
    }
}
