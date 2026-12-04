using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.Boms;

/// <summary>
/// Adds one line to a DRAFT BOM. An ACTIVE BOM is frozen — a change means a
/// new BOM version. The same raw SKU cannot appear twice on one BOM.
/// </summary>
public sealed record AddBomLineCommand(Guid BomId, AddBomLineRequest Request) : ICommand<BomResponse>;

public sealed class AddBomLineCommandValidator : AbstractValidator<AddBomLineCommand>
{
    public AddBomLineCommandValidator()
    {
        RuleFor(x => x.BomId).NotEmpty();
        RuleFor(x => x.Request.RawSkuId).NotEmpty();
        RuleFor(x => x.Request.QtyPerUnit).GreaterThan(0);
        RuleFor(x => x.Request.ScrapPct).InclusiveBetween(0, 100)
            .When(x => x.Request.ScrapPct.HasValue);
    }
}

public sealed class AddBomLineCommandHandler : IRequestHandler<AddBomLineCommand, Result<BomResponse>>
{
    private readonly IBomRepository _boms;
    private readonly IBomLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public AddBomLineCommandHandler(IBomRepository boms, IBomLineRepository lines, IUnitOfWork uow)
    {
        _boms = boms;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<BomResponse>> Handle(AddBomLineCommand cmd, CancellationToken ct)
    {
        var bom = await _boms.GetByIdAsync(cmd.BomId, ct);
        if (bom is null)
        {
            return Result<BomResponse>.Failure(Errors.NotFound($"BOM {cmd.BomId} was not found."));
        }

        if (bom.Status != Domain.Bom.Draft)
        {
            return Result<BomResponse>.Failure(Errors.Validation(
                $"Lines can only be added to a DRAFT BOM (current status: {bom.Status})."));
        }

        if (await _lines.ExistsAsync(l => l.BomId == bom.Id && l.RawSkuId == cmd.Request.RawSkuId, ct))
        {
            return Result<BomResponse>.Failure(Errors.Conflict(
                "This raw SKU is already on the BOM."));
        }

        var created = Domain.BomLine.Create(bom.Id, cmd.Request.RawSkuId, cmd.Request.UomId,
            cmd.Request.QtyPerUnit, cmd.Request.ScrapPct);
        if (created.IsFailure)
        {
            return Result<BomResponse>.Failure(created.Error!);
        }

        _lines.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);

        var lines = await _lines.ListAsync(l => l.BomId == bom.Id,
            new PaginationParams(1, 500), ct);
        return Result<BomResponse>.Success(BomResponse.From(bom, lines.Items));
    }
}
