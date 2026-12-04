using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.StorageLocations;

public sealed record GetStorageLocationByIdQuery(Guid StorageLocationId)
    : IQuery<StorageLocationResponse>;

public sealed class GetStorageLocationByIdQueryValidator
    : AbstractValidator<GetStorageLocationByIdQuery>
{
    public GetStorageLocationByIdQueryValidator()
    {
        RuleFor(x => x.StorageLocationId).NotEmpty();
    }
}

public sealed class GetStorageLocationByIdQueryHandler
    : IRequestHandler<GetStorageLocationByIdQuery, Result<StorageLocationResponse>>
{
    private readonly IStorageLocationRepository _locations;

    public GetStorageLocationByIdQueryHandler(IStorageLocationRepository locations)
    {
        _locations = locations;
    }

    public async Task<Result<StorageLocationResponse>> Handle(GetStorageLocationByIdQuery query,
        CancellationToken ct)
    {
        var location = await _locations.GetByIdAsync(query.StorageLocationId, ct);
        if (location is null)
        {
            return Result<StorageLocationResponse>.Failure(Errors.NotFound("StorageLocation"));
        }

        return Result<StorageLocationResponse>.Success(StorageLocationResponse.From(location));
    }
}
