using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Commands.Skus;

/// <summary>Creates a SKU. Outbox <c>CatalogSkuCreated</c> with the real Id (assigned in the domain ctor).</summary>
public sealed record CreateSkuCommand(CreateSkuRequest Request) : ICommand<SkuResponse>;

public sealed class CreateSkuCommandValidator : AbstractValidator<CreateSkuCommand>
{
    public CreateSkuCommandValidator()
    {
        RuleFor(x => x.Request.SkuCode).NotEmpty().MaximumLength(64);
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

public sealed class CreateSkuCommandHandler : IRequestHandler<CreateSkuCommand, Result<SkuResponse>>
{
    private readonly ISkuRepository _skus;
    private readonly ICategoryRepository _categories;
    private readonly IBrandRepository _brands;
    private readonly IUomRepository _uoms;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateSkuCommandHandler(ISkuRepository skus, ICategoryRepository categories,
        IBrandRepository brands, IUomRepository uoms, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _skus = skus;
        _categories = categories;
        _brands = brands;
        _uoms = uoms;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<SkuResponse>> Handle(CreateSkuCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;
        var created = Domain.Sku.Create(request.SkuCode, request.Name, request.CategoryId,
            request.BrandId, request.BaseUomId, request.MakeOrBuy, request.HsnCode, request.Barcode,
            request.PluCode);
        if (created.IsFailure)
        {
            return Result<SkuResponse>.Failure(created.Error!);
        }

        var refs = await ValidateReferencesAsync(request.CategoryId, request.BrandId, request.BaseUomId, ct);
        if (refs.IsFailure)
        {
            return Result<SkuResponse>.Failure(refs.Error!);
        }

        if (!string.IsNullOrWhiteSpace(request.Barcode)
            && await _skus.ExistsAsync(s => s.Barcode == request.Barcode.Trim(), ct))
            return Result<SkuResponse>.Failure(Errors.Conflict(
                $"Barcode '{request.Barcode}' is already assigned to another SKU."));
        if (!string.IsNullOrWhiteSpace(request.PluCode)
            && await _skus.ExistsAsync(s => s.PluCode == request.PluCode.Trim(), ct))
            return Result<SkuResponse>.Failure(Errors.Conflict(
                $"PLU '{request.PluCode}' is already assigned to another SKU."));
        if (await _skus.ExistsAsync(s => s.SkuCode == request.SkuCode, ct))
        {
            return Result<SkuResponse>.Failure(Errors.Conflict($"SKU code '{request.SkuCode}' already exists."));
        }

        var sku = created.Value!;
        _skus.Add(sku);
        // Same SaveChanges as the entity: the event and the row commit or roll back together.
        await _outbox.AddAsync("Sku", sku.Id, nameof(CatalogSkuCreated),
            new CatalogSkuCreated(_tenant.TenantId, sku.Id, sku.SkuCode, sku.Name, DateTimeOffset.UtcNow,
                sku.CategoryId, sku.BrandId, sku.BaseUomId, sku.HsnCode, sku.Barcode,
                sku.PluCode, sku.IsActive), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<SkuResponse>.Failure(Errors.Conflict($"SKU code '{request.SkuCode}' already exists."));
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
