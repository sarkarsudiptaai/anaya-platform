using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Users;

/// <summary>
/// Replaces the set of stores a user is allowed to work in. No outbox event is
/// defined for store assignments.
/// </summary>
public sealed record SetUserStoresCommand(Guid UserId, IReadOnlyList<Guid> StoreIds) : ICommand;

public sealed class SetUserStoresCommandValidator : AbstractValidator<SetUserStoresCommand>
{
    public SetUserStoresCommandValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleForEach(x => x.StoreIds).NotEmpty();
    }
}

public sealed class SetUserStoresCommandHandler : IRequestHandler<SetUserStoresCommand, Result>
{
    private readonly IUserRepository _users;
    private readonly IRepository<Store> _stores;
    private readonly IRepository<UserStore> _userStores;
    private readonly IUnitOfWork _uow;
    private readonly ITenantProvider _tenant;

    public SetUserStoresCommandHandler(
        IUserRepository users,
        IRepository<Store> stores,
        IRepository<UserStore> userStores,
        IUnitOfWork uow,
        ITenantProvider tenant)
    {
        _users = users;
        _stores = stores;
        _userStores = userStores;
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result> Handle(SetUserStoresCommand cmd, CancellationToken ct)
    {
        if (await _users.GetByIdAsync(cmd.UserId, ct) is null)
        {
            return Result.Failure(Errors.NotFound($"User {cmd.UserId}"));
        }

        foreach (var storeId in cmd.StoreIds)
        {
            if (await _stores.GetByIdAsync(storeId, ct) is null)
            {
                return Result.Failure(Errors.NotFound($"Store {storeId}"));
            }
        }

        var wanted = cmd.StoreIds.ToHashSet();
        var existing = await _userStores.ListAsync(
            us => us.UserId == cmd.UserId, new PaginationParams(1, 100), ct);
        var existingStoreIds = existing.Items.Select(us => us.StoreId).ToHashSet();

        foreach (var link in existing.Items.Where(us => !wanted.Contains(us.StoreId)))
        {
            _userStores.Remove(link);
        }

        foreach (var storeId in wanted.Where(id => !existingStoreIds.Contains(id)))
        {
            _userStores.Add(UserStore.Create(_tenant.TenantId, cmd.UserId, storeId).Value!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
