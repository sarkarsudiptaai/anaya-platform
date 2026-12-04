using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.Batches;

public sealed record GetBatchByIdQuery(Guid BatchId) : IQuery<BatchResponse>;

public sealed class GetBatchByIdQueryValidator : AbstractValidator<GetBatchByIdQuery>
{
    public GetBatchByIdQueryValidator()
    {
        RuleFor(x => x.BatchId).NotEmpty();
    }
}

public sealed class GetBatchByIdQueryHandler : IRequestHandler<GetBatchByIdQuery, Result<BatchResponse>>
{
    private readonly IBatchRepository _batches;

    public GetBatchByIdQueryHandler(IBatchRepository batches)
    {
        _batches = batches;
    }

    public async Task<Result<BatchResponse>> Handle(GetBatchByIdQuery query, CancellationToken ct)
    {
        var batch = await _batches.GetByIdAsync(query.BatchId, ct);
        if (batch is null)
        {
            return Result<BatchResponse>.Failure(Errors.NotFound("Batch"));
        }

        return Result<BatchResponse>.Success(BatchResponse.From(batch));
    }
}
