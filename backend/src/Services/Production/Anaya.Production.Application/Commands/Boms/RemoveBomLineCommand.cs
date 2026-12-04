using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.Boms;

/// <summary>Removes one line from a DRAFT BOM. An ACTIVE BOM is frozen.</summary>
public sealed record RemoveBomLineCommand(Guid BomId, Guid BomLineId) : ICommand<BomResponse>;

public sealed class RemoveBomLineCommandValidator : AbstractValidator<RemoveBomLineCommand>
{
    public RemoveBomLineCommandValidator()
    {
        RuleFor(x => x.BomId).NotEmpty();
        RuleFor(x => x.BomLineId).NotEmpty();
    }
}

public sealed class RemoveBomLineCommandHandler : IRequestHandler<RemoveBomLineCommand, Result<BomResponse>>
{
    private readonly IBomRepository _boms;
    private readonly IBomLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public RemoveBomLineCommandHandler(IBomRepository boms, IBomLineRepository lines, IUnitOfWork uow)
    {
        _boms = boms;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<BomResponse>> Handle(RemoveBomLineCommand cmd, CancellationToken ct)
    {
        var bom = await _boms.GetByIdAsync(cmd.BomId, ct);
        if (bom is null)
        {
            return Result<BomResponse>.Failure(Errors.NotFound($"BOM {cmd.BomId} was not found."));
        }

        if (bom.Status != Domain.Bom.Draft)
        {
            return Result<BomResponse>.Failure(Errors.Validation(
                $"Lines can only be removed from a DRAFT BOM (current status: {bom.Status})."));
        }

        var line = await _lines.GetByIdAsync(cmd.BomLineId, ct);
        if (line is null || line.BomId != bom.Id)
        {
            return Result<BomResponse>.Failure(Errors.NotFound($"BOM line {cmd.BomLineId} was not found on this BOM."));
        }

        _lines.Remove(line);
        await _uow.SaveChangesAsync(ct);

        var lines = await _lines.ListAsync(l => l.BomId == bom.Id,
            new PaginationParams(1, 500), ct);
        return Result<BomResponse>.Success(BomResponse.From(bom, lines.Items));
    }
}
