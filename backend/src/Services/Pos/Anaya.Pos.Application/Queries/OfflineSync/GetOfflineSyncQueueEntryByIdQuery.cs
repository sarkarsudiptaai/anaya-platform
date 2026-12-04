using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.OfflineSync;

public sealed record GetOfflineSyncQueueEntryByIdQuery(Guid QueueId)
    : IQuery<OfflineSyncQueueResponse>;

public sealed class GetOfflineSyncQueueEntryByIdQueryValidator
    : AbstractValidator<GetOfflineSyncQueueEntryByIdQuery>
{
    public GetOfflineSyncQueueEntryByIdQueryValidator()
    {
        RuleFor(x => x.QueueId).NotEmpty();
    }
}

public sealed class GetOfflineSyncQueueEntryByIdQueryHandler
    : IRequestHandler<GetOfflineSyncQueueEntryByIdQuery, Result<OfflineSyncQueueResponse>>
{
    private readonly IOfflineSyncQueueRepository _queue;

    public GetOfflineSyncQueueEntryByIdQueryHandler(IOfflineSyncQueueRepository queue)
    {
        _queue = queue;
    }

    public async Task<Result<OfflineSyncQueueResponse>> Handle(
        GetOfflineSyncQueueEntryByIdQuery query, CancellationToken ct)
    {
        var entry = await _queue.GetByIdAsync(query.QueueId, ct);
        if (entry is null)
        {
            return Result<OfflineSyncQueueResponse>.Failure(Errors.NotFound("OfflineSyncQueue"));
        }

        return Result<OfflineSyncQueueResponse>.Success(OfflineSyncQueueResponse.From(entry));
    }
}
