using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.Caching.Distributed;

namespace Anaya.Catalog.Application.Commands.Skus;

/// <summary>Updates a SKU. Outbox <c>CatalogSkuUpdated</c>. Clears the cached SKU entry.</summary>
public sealed record UpdateSkuCommand(Guid SkuId, UpdateSkuRequest Request) : ICommand<SkuResponse>;

public sealed class UpdateSkuCommandValidator : AbstractValidator<UpdateSkuCommand>
{
    public UpdateSkuCommandValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.CategoryId).NotEmpty();
        RuleFor(x => x.Request.BaseUomId).NotEmpty();
        RuleFor(x => x.Request.MakeOrBuy).NotEmpty()
            .Must(v => v is not null && v.Trim().ToUpperInvariant() is "MAKE" or "BUY")
            .WithMessage("MakeOrBuy must be MAKE or BUY.");
        RuleFor(x => x.Request.HsnCode).MaximumLength(64).When(x => x.Request.HsnCode is not null);
        RuleFor(x => x.Request.Barcode).MaximumLength(64).When(x => x.Request.Barcode is not null);
    }
}

public sealed class UpdateSkuCommandHandler : IRequestHandler<UpdateSkuCommand, Result<SkuResponse>>
{
    private readonly ISkuRepository _skus;
    private readonly ICategoryRepository _categories;
    private readonly IBrandRepository _brands;
    private readonly IUomRepository _uoms;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly IDistributedCache? _cache;

    public UpdateSkuCommandHandler(ISkuRepository skus, ICategoryRepository categories,
        IBrandRepository brands, IUomRepository uoms, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant, IDistributedCache? cache = null)
    {
        _skus = skus;
        _categories = categories;
        _brands = brands;
        _uoms = uoms;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
        _cache = cache;
    }

    public async Task<Result<SkuResponse>> Handle(UpdateSkuCommand cmd, CancellationToken ct)
    {
        var sku = await _skus.GetByIdAsync(cmd.SkuId, ct);
        if (sku is null)
        {
            return Result<SkuResponse>.Failure(Errors.NotFound($"SKU {cmd.SkuId} was not found."));
        }

        var request = cmd.Request;
        var refs = await ValidateReferencesAsync(request.CategoryId, request.BrandId, request.BaseUomId, ct);
        if (refs.IsFailure)
        {
            return Result<SkuResponse>.Failure(refs.Error!);
        }

        var updated = sku.Update(request.Name, request.CategoryId, request.BrandId, request.BaseUomId,
            request.MakeOrBuy, request.HsnCode, request.Barcode, request.PluCode);
        if (updated.IsFailure)
        {
            return Result<SkuResponse>.Failure(updated.Error!);
        }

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

    private async Task<Result> ValidateReferencesAsync(Guid categoryId, Guid? brandId, Guid baseUomId,
        CancellationToken ct)
    {
        if (!await _categories.ExistsAsync(c => c.Id == categoryId, ct))
        {
            return Result.Failure(Errors.Validation("Category does not exist."));
        }

        if (brandId.HasValue && !await _brands.ExistsAsync(b => b.Id == brandId.Value, ct))
        {
            return Result.Failure(Errors.Validation("Brand does not exist."));
        }

        if (!await _uoms.ExistsAsync(u => u.Id == baseUomId, ct))
        {
            return Result.Failure(Errors.Validation("Base UoM does not exist."));
        }

        return Result.Success();
    }
}
