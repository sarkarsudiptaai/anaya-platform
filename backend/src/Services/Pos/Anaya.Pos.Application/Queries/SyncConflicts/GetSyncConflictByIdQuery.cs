using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.SyncConflicts;

public sealed record GetSyncConflictByIdQuery(Guid ConflictId) : IQuery<SyncConflictResponse>;

public sealed class GetSyncConflictByIdQueryValidator
    : AbstractValidator<GetSyncConflictByIdQuery>
{
    public GetSyncConflictByIdQueryValidator()
    {
        RuleFor(x => x.ConflictId).NotEmpty();
    }
}

public sealed class GetSyncConflictByIdQueryHandler
    : IRequestHandler<GetSyncConflictByIdQuery, Result<SyncConflictResponse>>
{
    private readonly ISyncConflictRepository _conflicts;

    public GetSyncConflictByIdQueryHandler(ISyncConflictRepository conflicts)
    {
        _conflicts = conflicts;
    }

    public async Task<Result<SyncConflictResponse>> Handle(GetSyncConflictByIdQuery query,
        CancellationToken ct)
    {
        var conflict = await _conflicts.GetByIdAsync(query.ConflictId, ct);
        if (conflict is null)
        {
            return Result<SyncConflictResponse>.Failure(Errors.NotFound("SyncConflict"));
        }

        return Result<SyncConflictResponse>.Success(SyncConflictResponse.From(conflict));
    }
}
