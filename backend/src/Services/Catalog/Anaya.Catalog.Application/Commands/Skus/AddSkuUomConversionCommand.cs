using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Commands.Skus;

/// <summary>Adds a unit conversion for a SKU. No outbox event.</summary>
public sealed record AddSkuUomConversionCommand(Guid SkuId, CreateSkuUomConversionRequest Request)
    : ICommand<SkuUomConversionResponse>;

public sealed class AddSkuUomConversionCommandValidator : AbstractValidator<AddSkuUomConversionCommand>
{
    public AddSkuUomConversionCommandValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
        RuleFor(x => x.Request.FromUomId).NotEmpty();
        RuleFor(x => x.Request.ToUomId).NotEmpty()
            .NotEqual(x => x.Request.FromUomId)
            .WithMessage("FromUomId and ToUomId must be different units.");
        RuleFor(x => x.Request.Factor).GreaterThan(0);
    }
}

public sealed class AddSkuUomConversionCommandHandler
    : IRequestHandler<AddSkuUomConversionCommand, Result<SkuUomConversionResponse>>
{
    private readonly ISkuRepository _skus;
    private readonly IUomRepository _uoms;
    private readonly ISkuUomConversionRepository _conversions;
    private readonly IUnitOfWork _uow;

    public AddSkuUomConversionCommandHandler(ISkuRepository skus, IUomRepository uoms,
        ISkuUomConversionRepository conversions, IUnitOfWork uow)
    {
        _skus = skus;
        _uoms = uoms;
        _conversions = conversions;
        _uow = uow;
    }

    public async Task<Result<SkuUomConversionResponse>> Handle(AddSkuUomConversionCommand cmd, CancellationToken ct)
    {
        if (!await _skus.ExistsAsync(s => s.Id == cmd.SkuId, ct))
        {
            return Result<SkuUomConversionResponse>.Failure(Errors.NotFound($"SKU {cmd.SkuId} was not found."));
        }

        if (!await _uoms.ExistsAsync(u => u.Id == cmd.Request.FromUomId, ct))
        {
            return Result<SkuUomConversionResponse>.Failure(Errors.Validation("From UoM does not exist."));
        }

        if (!await _uoms.ExistsAsync(u => u.Id == cmd.Request.ToUomId, ct))
        {
            return Result<SkuUomConversionResponse>.Failure(Errors.Validation("To UoM does not exist."));
        }

        var created = Domain.SkuUomConversion.Create(cmd.SkuId, cmd.Request.FromUomId,
            cmd.Request.ToUomId, cmd.Request.Factor);
        if (created.IsFailure)
        {
            return Result<SkuUomConversionResponse>.Failure(created.Error!);
        }

        var conversion = created.Value!;
        _conversions.Add(conversion);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<SkuUomConversionResponse>.Failure(
                Errors.Conflict("A conversion for this SKU and unit pair already exists."));
        }

        return Result<SkuUomConversionResponse>.Success(SkuUomConversionResponse.From(conversion));
    }
}
