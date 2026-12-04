using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.Boms;

/// <summary>
/// The ACTIVE BOM for a finished SKU, with its lines. Work orders are raised
/// against this BOM — there is at most one ACTIVE version per SKU.
/// </summary>
public sealed record GetActiveBomForSkuQuery(Guid FgSkuId) : IQuery<BomResponse>;

public sealed class GetActiveBomForSkuQueryValidator : AbstractValidator<GetActiveBomForSkuQuery>
{
    public GetActiveBomForSkuQueryValidator()
    {
        RuleFor(x => x.FgSkuId).NotEmpty();
    }
}

public sealed class GetActiveBomForSkuQueryHandler : IRequestHandler<GetActiveBomForSkuQuery, Result<BomResponse>>
{
    private readonly IBomRepository _boms;
    private readonly IBomLineRepository _lines;

    public GetActiveBomForSkuQueryHandler(IBomRepository boms, IBomLineRepository lines)
    {
        _boms = boms;
        _lines = lines;
    }

    public async Task<Result<BomResponse>> Handle(GetActiveBomForSkuQuery query, CancellationToken ct)
    {
        var page = await _boms.ListAsync(b => b.FgSkuId == query.FgSkuId && b.Status == Domain.Bom.Active,
            new PaginationParams(1, 1), ct);
        var bom = page.Items.FirstOrDefault();
        if (bom is null)
        {
            return Result<BomResponse>.Failure(Errors.NotFound(
                $"No ACTIVE BOM exists for finished SKU {query.FgSkuId}."));
        }

        var lines = await _lines.ListAsync(l => l.BomId == bom.Id,
            new PaginationParams(1, 500), ct);
        return Result<BomResponse>.Success(BomResponse.From(bom, lines.Items));
    }
}
