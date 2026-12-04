using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.Boms;

/// <summary>
/// Activates a DRAFT BOM. Only one ACTIVE BOM per finished SKU: activating
/// while another version is ACTIVE fails — archive the old one first. Work
/// orders are raised against ACTIVE BOMs only.
/// </summary>
public sealed record ActivateBomCommand(Guid BomId) : ICommand<BomResponse>;

public sealed class ActivateBomCommandValidator : AbstractValidator<ActivateBomCommand>
{
    public ActivateBomCommandValidator()
    {
        RuleFor(x => x.BomId).NotEmpty();
    }
}

public sealed class ActivateBomCommandHandler : IRequestHandler<ActivateBomCommand, Result<BomResponse>>
{
    private readonly IBomRepository _boms;
    private readonly IBomLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public ActivateBomCommandHandler(IBomRepository boms, IBomLineRepository lines, IUnitOfWork uow)
    {
        _boms = boms;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<BomResponse>> Handle(ActivateBomCommand cmd, CancellationToken ct)
    {
        var bom = await _boms.GetByIdAsync(cmd.BomId, ct);
        if (bom is null)
        {
            return Result<BomResponse>.Failure(Errors.NotFound($"BOM {cmd.BomId} was not found."));
        }

        if (await _boms.ExistsAsync(b => b.FgSkuId == bom.FgSkuId && b.Status == Domain.Bom.Active
            && b.Id != bom.Id, ct))
        {
            return Result<BomResponse>.Failure(Errors.Validation(
                "Another ACTIVE BOM already exists for this finished SKU — archive it first."));
        }

        var activated = bom.Activate();
        if (activated.IsFailure)
        {
            return Result<BomResponse>.Failure(activated.Error!);
        }

        await _uow.SaveChangesAsync(ct);

        var lines = await _lines.ListAsync(l => l.BomId == bom.Id,
            new PaginationParams(1, 500), ct);
        return Result<BomResponse>.Success(BomResponse.From(bom, lines.Items));
    }
}
