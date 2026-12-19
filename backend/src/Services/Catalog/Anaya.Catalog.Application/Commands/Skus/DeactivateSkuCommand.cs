using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.Caching.Distributed;

namespace Anaya.Catalog.Application.Commands.Skus;

/// <summary>
/// Deactivation is a state change, not a delete: history and ledger rows keep pointing at the SKU.
/// Outbox <c>CatalogSkuUpdated</c>. Clears the cached SKU entry.
/// </summary>
public sealed record DeactivateSkuCommand(Guid SkuId) : ICommand<SkuResponse>;

public sealed class DeactivateSkuCommandValidator : AbstractValidator<DeactivateSkuCommand>
{
    public DeactivateSkuCommandValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
    }
}

public sealed class DeactivateSkuCommandHandler : IRequestHandler<DeactivateSkuCommand, Result<SkuResponse>>
{
    private readonly ISkuRepository _skus;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IDistributedCache? _cache;

    public DeactivateSkuCommandHandler(ISkuRepository skus, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant, IDistributedCache? cache = null)
    {
        _skus = skus;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _cache = cache;
    }

    public async Task<Result<SkuResponse>> Handle(DeactivateSkuCommand cmd, CancellationToken ct)
    {
        var sku = await _skus.GetByIdAsync(cmd.SkuId, ct);
        if (sku is null)
        {
            return Result<SkuResponse>.Failure(Errors.NotFound($"SKU {cmd.SkuId} was not found."));
        }

        sku.Deactivate();
        await _outbox.AddAsync("Sku", sku.Id, nameof(CatalogSkuUpdated),
            new CatalogSkuUpdated(_tenant.TenantId, sku.Id, sku.SkuCode, DateTimeOffset.UtcNow,
                sku.Name, sku.CategoryId, sku.BrandId, sku.BaseUomId, sku.HsnCode,
                sku.Barcode, sku.PluCode, sku.IsActive), ct);
        await _uow.SaveChangesAsync(ct);

        if (_cache is not null)
        {
            await _cache.RemoveAsync($"sku:{_tenant.TenantId}:{sku.Id}", ct);
        }

        return Result<SkuResponse>.Success(SkuResponse.From(sku));
    }
}
