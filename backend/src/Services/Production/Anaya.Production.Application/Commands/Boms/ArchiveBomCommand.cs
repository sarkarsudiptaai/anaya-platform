using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.Boms;

/// <summary>Archives an ACTIVE BOM. Archived BOMs can never be used for new work orders.</summary>
public sealed record ArchiveBomCommand(Guid BomId) : ICommand<BomResponse>;

public sealed class ArchiveBomCommandValidator : AbstractValidator<ArchiveBomCommand>
{
    public ArchiveBomCommandValidator()
    {
        RuleFor(x => x.BomId).NotEmpty();
    }
}

public sealed class ArchiveBomCommandHandler : IRequestHandler<ArchiveBomCommand, Result<BomResponse>>
{
    private readonly IBomRepository _boms;
    private readonly IBomLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public ArchiveBomCommandHandler(IBomRepository boms, IBomLineRepository lines, IUnitOfWork uow)
    {
        _boms = boms;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<BomResponse>> Handle(ArchiveBomCommand cmd, CancellationToken ct)
    {
        var bom = await _boms.GetByIdAsync(cmd.BomId, ct);
        if (bom is null)
        {
            return Result<BomResponse>.Failure(Errors.NotFound($"BOM {cmd.BomId} was not found."));
        }

        var archived = bom.Archive();
        if (archived.IsFailure)
        {
            return Result<BomResponse>.Failure(archived.Error!);
        }

        await _uow.SaveChangesAsync(ct);

        var lines = await _lines.ListAsync(l => l.BomId == bom.Id,
            new PaginationParams(1, 500), ct);
        return Result<BomResponse>.Success(BomResponse.From(bom, lines.Items));
    }
}
