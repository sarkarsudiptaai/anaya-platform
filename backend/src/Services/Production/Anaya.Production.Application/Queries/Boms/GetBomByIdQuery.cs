using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.Boms;

/// <summary>One BOM with its lines.</summary>
public sealed record GetBomByIdQuery(Guid BomId) : IQuery<BomResponse>;

public sealed class GetBomByIdQueryValidator : AbstractValidator<GetBomByIdQuery>
{
    public GetBomByIdQueryValidator()
    {
        RuleFor(x => x.BomId).NotEmpty();
    }
}

public sealed class GetBomByIdQueryHandler : IRequestHandler<GetBomByIdQuery, Result<BomResponse>>
{
    private readonly IBomRepository _boms;
    private readonly IBomLineRepository _lines;

    public GetBomByIdQueryHandler(IBomRepository boms, IBomLineRepository lines)
    {
        _boms = boms;
        _lines = lines;
    }

    public async Task<Result<BomResponse>> Handle(GetBomByIdQuery query, CancellationToken ct)
    {
        var bom = await _boms.GetByIdAsync(query.BomId, ct);
        if (bom is null)
        {
            return Result<BomResponse>.Failure(Errors.NotFound($"BOM {query.BomId} was not found."));
        }

        var lines = await _lines.ListAsync(l => l.BomId == bom.Id,
            new PaginationParams(1, 500), ct);
        return Result<BomResponse>.Success(BomResponse.From(bom, lines.Items));
    }
}
