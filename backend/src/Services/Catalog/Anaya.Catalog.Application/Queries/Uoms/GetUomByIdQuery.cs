using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Uoms;

public sealed record GetUomByIdQuery(Guid UomId) : IQuery<UomResponse>;

public sealed class GetUomByIdQueryValidator : AbstractValidator<GetUomByIdQuery>
{
    public GetUomByIdQueryValidator()
    {
        RuleFor(x => x.UomId).NotEmpty();
    }
}

public sealed class GetUomByIdQueryHandler : IRequestHandler<GetUomByIdQuery, Result<UomResponse>>
{
    private readonly IUomRepository _uoms;

    public GetUomByIdQueryHandler(IUomRepository uoms)
    {
        _uoms = uoms;
    }

    public async Task<Result<UomResponse>> Handle(GetUomByIdQuery query, CancellationToken ct)
    {
        var uom = await _uoms.GetByIdAsync(query.UomId, ct);
        return uom is null
            ? Result<UomResponse>.Failure(Errors.NotFound($"UoM {query.UomId} was not found."))
            : Result<UomResponse>.Success(UomResponse.From(uom));
    }
}
