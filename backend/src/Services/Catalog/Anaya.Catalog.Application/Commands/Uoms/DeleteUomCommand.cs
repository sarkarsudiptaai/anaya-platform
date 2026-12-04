using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Commands.Uoms;

/// <summary>
/// Guarded hard delete: a UoM that is the base unit of a SKU or another UoM,
/// or used in a SKU conversion, cannot be deleted (409 Conflict). No outbox event.
/// </summary>
public sealed record DeleteUomCommand(Guid UomId) : ICommand;

public sealed class DeleteUomCommandValidator : AbstractValidator<DeleteUomCommand>
{
    public DeleteUomCommandValidator()
    {
        RuleFor(x => x.UomId).NotEmpty();
    }
}

public sealed class DeleteUomCommandHandler : IRequestHandler<DeleteUomCommand, Result>
{
    private readonly IUomRepository _uoms;
    private readonly ISkuRepository _skus;
    private readonly ISkuUomConversionRepository _conversions;
    private readonly IUnitOfWork _uow;

    public DeleteUomCommandHandler(IUomRepository uoms, ISkuRepository skus,
        ISkuUomConversionRepository conversions, IUnitOfWork uow)
    {
        _uoms = uoms;
        _skus = skus;
        _conversions = conversions;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteUomCommand cmd, CancellationToken ct)
    {
        var uom = await _uoms.GetByIdAsync(cmd.UomId, ct);
        if (uom is null)
        {
            return Result.Failure(Errors.NotFound($"UoM {cmd.UomId} was not found."));
        }

        if (await _skus.ExistsAsync(s => s.BaseUomId == cmd.UomId, ct))
        {
            return Result.Failure(Errors.Conflict("UoM is the base unit of one or more SKUs and cannot be deleted."));
        }

        if (await _uoms.ExistsAsync(u => u.BaseUomId == cmd.UomId, ct))
        {
            return Result.Failure(Errors.Conflict("UoM is the base unit of one or more UoMs and cannot be deleted."));
        }

        if (await _conversions.ExistsAsync(c => c.FromUomId == cmd.UomId || c.ToUomId == cmd.UomId, ct))
        {
            return Result.Failure(Errors.Conflict("UoM is used in one or more SKU conversions and cannot be deleted."));
        }

        _uoms.Remove(uom);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
