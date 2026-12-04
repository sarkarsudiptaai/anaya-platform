using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Putaways;

/// <summary>
/// Adds a line to a putaway: one SKU, one storage location, one quantity.
/// Allowed while the putaway is DRAFT or IN_PROGRESS. The location must exist
/// and belong to the putaway's warehouse — a line pointing at another
/// warehouse's location is a 400, not a silent mis-post. The same SKU may
/// appear on several lines at different locations (a receipt split across
/// locations). No outbox event: lines are internal until the putaway
/// completes.
/// </summary>
public sealed record AddPutawayLineCommand(Guid PutawayId, AddPutawayLineRequest Request)
    : ICommand<PutawayLineResponse>;

public sealed class AddPutawayLineCommandValidator : AbstractValidator<AddPutawayLineCommand>
{
    public AddPutawayLineCommandValidator()
    {
        RuleFor(x => x.PutawayId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.LocationId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
    }
}

public sealed class AddPutawayLineCommandHandler
    : IRequestHandler<AddPutawayLineCommand, Result<PutawayLineResponse>>
{
    private readonly IPutawayRepository _putaways;
    private readonly IPutawayLineRepository _lines;
    private readonly IStorageLocationRepository _locations;
    private readonly IUnitOfWork _uow;

    public AddPutawayLineCommandHandler(IPutawayRepository putaways,
        IPutawayLineRepository lines, IStorageLocationRepository locations, IUnitOfWork uow)
    {
        _putaways = putaways;
        _lines = lines;
        _locations = locations;
        _uow = uow;
    }

    public async Task<Result<PutawayLineResponse>> Handle(AddPutawayLineCommand cmd,
        CancellationToken ct)
    {
        var putaway = await _putaways.GetByIdAsync(cmd.PutawayId, ct);
        if (putaway is null)
        {
            return Result<PutawayLineResponse>.Failure(Errors.NotFound("Putaway"));
        }

        if (putaway.Status == Domain.Putaway.Completed)
        {
            return Result<PutawayLineResponse>.Failure(Errors.Validation(
                "Lines cannot be added to a COMPLETED putaway."));
        }

        var location = await _locations.GetByIdAsync(cmd.Request.LocationId, ct);
        if (location is null)
        {
            return Result<PutawayLineResponse>.Failure(Errors.NotFound("StorageLocation"));
        }

        if (location.WarehouseId != putaway.WarehouseId)
        {
            return Result<PutawayLineResponse>.Failure(Errors.Validation(
                "The storage location belongs to a different warehouse than this putaway."));
        }

        var created = Domain.PutawayLine.Create(cmd.PutawayId, cmd.Request.SkuId,
            cmd.Request.LocationId, cmd.Request.Qty);
        if (created.IsFailure)
        {
            return Result<PutawayLineResponse>.Failure(created.Error!);
        }

        var line = created.Value!;
        _lines.Add(line);
        await _uow.SaveChangesAsync(ct);
        return Result<PutawayLineResponse>.Success(PutawayLineResponse.From(line));
    }
}
