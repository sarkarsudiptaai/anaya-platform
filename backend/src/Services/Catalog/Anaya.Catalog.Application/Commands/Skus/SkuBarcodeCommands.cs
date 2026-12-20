using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Catalog.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Commands.Skus;

/// <summary>
/// Barcode register writes (Slice 7, S-E6.2): add a barcode to a SKU
/// (primary/pack/alias, pack multiplier in base units) and deactivate one.
/// A barcode already registered to ANY SKU in the tenant is a 409 — a scan
/// must never resolve to two products. The legacy skus.barcode column is
/// checked too, so the register cannot shadow another SKU's primary.
/// </summary>
public sealed record AddSkuBarcodeCommand(Guid SkuId, CreateSkuBarcodeRequest Request)
    : ICommand<SkuBarcodeResponse>;

public sealed class AddSkuBarcodeCommandValidator : AbstractValidator<AddSkuBarcodeCommand>
{
    public AddSkuBarcodeCommandValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.Request.Barcode).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Kind).NotEmpty();
        RuleFor(x => x.Request.QtyMultiplier).GreaterThan(0);
    }
}

public sealed class AddSkuBarcodeCommandHandler
    : IRequestHandler<AddSkuBarcodeCommand, Result<SkuBarcodeResponse>>
{
    private readonly ISkuRepository _skus;
    private readonly ISkuBarcodeRepository _barcodes;
    private readonly IUnitOfWork _uow;

    public AddSkuBarcodeCommandHandler(ISkuRepository skus,
        ISkuBarcodeRepository barcodes, IUnitOfWork uow)
    {
        _skus = skus; _barcodes = barcodes; _uow = uow;
    }

    public async Task<Result<SkuBarcodeResponse>> Handle(
        AddSkuBarcodeCommand cmd, CancellationToken ct)
    {
        var sku = await _skus.GetByIdAsync(cmd.SkuId, ct);
        if (sku is null)
            return Result<SkuBarcodeResponse>.Failure(Errors.NotFound("Sku"));
        var code = cmd.Request.Barcode.Trim();
        if (await _barcodes.ExistsAsync(b => b.Barcode == code && b.IsActive, ct))
            return Result<SkuBarcodeResponse>.Failure(Errors.Conflict(
                $"Barcode '{code}' is already registered to a SKU in this tenant."));
        if (await _skus.ExistsAsync(s => s.Barcode == code && s.Id != cmd.SkuId, ct))
            return Result<SkuBarcodeResponse>.Failure(Errors.Conflict(
                $"Barcode '{code}' is the primary barcode of another SKU."));
        var created = SkuBarcode.Create(cmd.SkuId, code, cmd.Request.Kind,
            cmd.Request.QtyMultiplier, cmd.Request.UomCode);
        if (created.IsFailure)
            return Result<SkuBarcodeResponse>.Failure(created.Error!);
        _barcodes.Add(created.Value!);
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
            when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<SkuBarcodeResponse>.Failure(Errors.Conflict(
                $"Barcode '{code}' is already registered to a SKU in this tenant."));
        }
        return Result<SkuBarcodeResponse>.Success(
            SkuBarcodeResponse.From(created.Value!));
    }
}

public sealed record DeactivateSkuBarcodeCommand(Guid BarcodeId)
    : ICommand<SkuBarcodeResponse>;

public sealed class DeactivateSkuBarcodeCommandValidator
    : AbstractValidator<DeactivateSkuBarcodeCommand>
{
    public DeactivateSkuBarcodeCommandValidator() =>
        RuleFor(x => x.BarcodeId).NotEmpty();
}

public sealed class DeactivateSkuBarcodeCommandHandler
    : IRequestHandler<DeactivateSkuBarcodeCommand, Result<SkuBarcodeResponse>>
{
    private readonly ISkuBarcodeRepository _barcodes;
    private readonly IUnitOfWork _uow;

    public DeactivateSkuBarcodeCommandHandler(ISkuBarcodeRepository barcodes,
        IUnitOfWork uow)
    {
        _barcodes = barcodes; _uow = uow;
    }

    public async Task<Result<SkuBarcodeResponse>> Handle(
        DeactivateSkuBarcodeCommand cmd, CancellationToken ct)
    {
        var row = await _barcodes.GetByIdAsync(cmd.BarcodeId, ct);
        if (row is null)
            return Result<SkuBarcodeResponse>.Failure(
                Errors.NotFound("SkuBarcode"));
        row.Deactivate();
        await _uow.SaveChangesAsync(ct);
        return Result<SkuBarcodeResponse>.Success(SkuBarcodeResponse.From(row));
    }
}
