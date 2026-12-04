using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.Commands.Stores;

/// <summary>Creates a store (HQ, STORE or WAREHOUSE). Code is unique per tenant.</summary>
public sealed record CreateStoreCommand(Guid? RegionId, string Code, string Name, string StoreType)
    : ICommand<StoreDto>;

public sealed class CreateStoreCommandValidator : AbstractValidator<CreateStoreCommand>
{
    public CreateStoreCommandValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.StoreType).NotEmpty()
            .Must(v => v.Trim().ToUpperInvariant() is Store.Hq or Store.StoreType or Store.Warehouse)
            .WithMessage("StoreType must be HQ, STORE or WAREHOUSE.");
    }
}

public sealed class CreateStoreCommandHandler : IRequestHandler<CreateStoreCommand, Result<StoreDto>>
{
    private readonly IRepository<Region> _regions;
    private readonly IRepository<Store> _stores;
    private readonly IUnitOfWork _uow;
    private readonly ITenantProvider _tenant;

    public CreateStoreCommandHandler(
        IRepository<Region> regions,
        IRepository<Store> stores,
        IUnitOfWork uow,
        ITenantProvider tenant)
    {
        _regions = regions;
        _stores = stores;
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<StoreDto>> Handle(CreateStoreCommand cmd, CancellationToken ct)
    {
        if (cmd.RegionId is not null && await _regions.GetByIdAsync(cmd.RegionId.Value, ct) is null)
        {
            return Result<StoreDto>.Failure(Errors.NotFound($"Region {cmd.RegionId}"));
        }

        if (await _stores.ExistsAsync(s => s.Code == cmd.Code, ct))
        {
            return Result<StoreDto>.Failure(Errors.Conflict($"Store code '{cmd.Code}' already exists."));
        }

        var created = Store.Create(_tenant.TenantId, cmd.RegionId, cmd.Code, cmd.Name, cmd.StoreType);
        if (created.IsFailure)
        {
            return Result<StoreDto>.Failure(created.Error!);
        }

        var store = created.Value!;
        _stores.Add(store);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<StoreDto>.Failure(Errors.Conflict($"Store code '{cmd.Code}' already exists."));
        }

        return Result<StoreDto>.Success(StoreDto.From(store));
    }
}
