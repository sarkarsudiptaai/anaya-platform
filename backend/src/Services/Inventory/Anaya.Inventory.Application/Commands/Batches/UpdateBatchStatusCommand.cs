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

    public UpdateBatchStatusCommandHandler(IBatchRepository batches, IUnitOfWork uow)
    {
        _batches = batches;
        _uow = uow;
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

        await _uow.SaveChangesAsync(ct);
        return Result<BatchResponse>.Success(BatchResponse.From(batch));
    }
}
