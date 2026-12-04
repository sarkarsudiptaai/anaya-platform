using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Production.Application.Commands.Boms;

/// <summary>
/// Creates a BOM (DRAFT) with its lines. The version is part of the request:
/// a new bill version is a new row, never an edit. Outbox
/// <c>ProductionBomCreated</c> with the real Id.
/// </summary>
public sealed record CreateBomCommand(CreateBomRequest Request) : ICommand<BomResponse>;

public sealed class CreateBomCommandValidator : AbstractValidator<CreateBomCommand>
{
    public CreateBomCommandValidator()
    {
        RuleFor(x => x.Request.FgSkuId).NotEmpty();
        RuleFor(x => x.Request.Version).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Request.Lines).NotEmpty();
        RuleForEach(x => x.Request.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.RawSkuId).NotEmpty();
            line.RuleFor(l => l.QtyPerUnit).GreaterThan(0);
            line.RuleFor(l => l.ScrapPct).InclusiveBetween(0, 100)
                .When(l => l.ScrapPct.HasValue);
        });
    }
}

public sealed class CreateBomCommandHandler : IRequestHandler<CreateBomCommand, Result<BomResponse>>
{
    private readonly IBomRepository _boms;
    private readonly IBomLineRepository _lines;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateBomCommandHandler(IBomRepository boms, IBomLineRepository lines,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _boms = boms;
        _lines = lines;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<BomResponse>> Handle(CreateBomCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _boms.ExistsAsync(b => b.FgSkuId == request.FgSkuId && b.Version == request.Version, ct))
        {
            return Result<BomResponse>.Failure(Errors.Conflict(
                $"BOM version {request.Version} already exists for this finished SKU."));
        }

        var created = Domain.Bom.Create(request.FgSkuId, request.Version, request.EffectiveFrom);
        if (created.IsFailure)
        {
            return Result<BomResponse>.Failure(created.Error!);
        }

        var bom = created.Value!;
        var lines = new List<Domain.BomLine>();
        var seenRawSkus = new HashSet<Guid>();
        foreach (var item in request.Lines)
        {
            if (!seenRawSkus.Add(item.RawSkuId))
            {
                return Result<BomResponse>.Failure(Errors.Validation(
                    "A BOM cannot list the same raw SKU twice."));
            }

            var line = Domain.BomLine.Create(bom.Id, item.RawSkuId, item.UomId,
                item.QtyPerUnit, item.ScrapPct);
            if (line.IsFailure)
            {
                return Result<BomResponse>.Failure(line.Error!);
            }

            lines.Add(line.Value!);
        }

        _boms.Add(bom);
        foreach (var line in lines)
        {
            _lines.Add(line);
        }

        await _outbox.AddAsync("Bom", bom.Id, nameof(ProductionBomCreated),
            new ProductionBomCreated(_tenant.TenantId, bom.Id, bom.FgSkuId, bom.Version,
                DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<BomResponse>.Failure(Errors.Conflict(
                $"BOM version {request.Version} already exists for this finished SKU."));
        }

        return Result<BomResponse>.Success(BomResponse.From(bom, lines));
    }
}
