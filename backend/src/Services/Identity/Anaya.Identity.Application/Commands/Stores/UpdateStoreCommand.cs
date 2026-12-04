using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Stores;

/// <summary>Renames a store / moves it to another region / changes its type. The store code never changes.</summary>
public sealed record UpdateStoreCommand(Guid StoreId, string Name, Guid? RegionId, string StoreType)
    : ICommand<StoreDto>;

public sealed class UpdateStoreCommandValidator : AbstractValidator<UpdateStoreCommand>
{
    public UpdateStoreCommandValidator()
    {
        RuleFor(x => x.StoreId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.StoreType).NotEmpty()
            .Must(v => v.Trim().ToUpperInvariant() is Store.Hq or Store.StoreType or Store.Warehouse)
            .WithMessage("StoreType must be HQ, STORE or WAREHOUSE.");
    }
}

public sealed class UpdateStoreCommandHandler : IRequestHandler<UpdateStoreCommand, Result<StoreDto>>
{
    private readonly IRepository<Region> _regions;
    private readonly IRepository<Store> _stores;
    private readonly IUnitOfWork _uow;

    public UpdateStoreCommandHandler(IRepository<Region> regions, IRepository<Store> stores, IUnitOfWork uow)
    {
        _regions = regions;
        _stores = stores;
        _uow = uow;
    }

    public async Task<Result<StoreDto>> Handle(UpdateStoreCommand cmd, CancellationToken ct)
    {
        var store = await _stores.GetByIdAsync(cmd.StoreId, ct);
        if (store is null)
        {
            return Result<StoreDto>.Failure(Errors.NotFound($"Store {cmd.StoreId}"));
        }

        if (cmd.RegionId is not null && await _regions.GetByIdAsync(cmd.RegionId.Value, ct) is null)
        {
            return Result<StoreDto>.Failure(Errors.NotFound($"Region {cmd.RegionId}"));
        }

        var updated = store.Update(cmd.Name, cmd.RegionId, cmd.StoreType);
        if (updated.IsFailure)
        {
            return Result<StoreDto>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<StoreDto>.Success(StoreDto.From(store));
    }
}
