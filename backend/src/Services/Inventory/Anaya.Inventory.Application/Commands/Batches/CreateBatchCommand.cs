using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Inventory.Application.Commands.Batches;

/// <summary>
/// Creates a batch for a SKU. Batch code is unique per (tenant, SKU) — a
/// duplicate returns 409. Batches carry no outbox event: nothing downstream
/// reacts to a batch existing, only to stock moving in or out of one.
/// </summary>
public sealed record CreateBatchCommand(CreateBatchRequest Request) : ICommand<BatchResponse>;

public sealed class CreateBatchCommandValidator : AbstractValidator<CreateBatchCommand>
{
    public CreateBatchCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.BatchCode).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Request.ExpiryDate).GreaterThanOrEqualTo(x => x.Request.ManufacturingDate)
            .When(x => x.Request.ManufacturingDate.HasValue && x.Request.ExpiryDate.HasValue)
            .WithMessage("ExpiryDate must not be before ManufacturingDate.");
    }
}

public sealed class CreateBatchCommandHandler : IRequestHandler<CreateBatchCommand, Result<BatchResponse>>
{
    private readonly IBatchRepository _batches;
    private readonly IUnitOfWork _uow;

    public CreateBatchCommandHandler(IBatchRepository batches, IUnitOfWork uow)
    {
        _batches = batches;
        _uow = uow;
    }

    public async Task<Result<BatchResponse>> Handle(CreateBatchCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _batches.ExistsAsync(b => b.SkuId == request.SkuId
            && b.BatchCode == request.BatchCode, ct))
        {
            return Result<BatchResponse>.Failure(Errors.Conflict(
                $"Batch {request.BatchCode} already exists for this SKU."));
        }

        var created = Domain.Batch.Create(request.SkuId, request.BatchCode,
            request.ManufacturingDate, request.ExpiryDate);
        if (created.IsFailure)
        {
            return Result<BatchResponse>.Failure(created.Error!);
        }

        var batch = created.Value!;
        _batches.Add(batch);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<BatchResponse>.Failure(Errors.Conflict(
                $"Batch {request.BatchCode} already exists for this SKU."));
        }

        return Result<BatchResponse>.Success(BatchResponse.From(batch));
    }
}
