using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.Picks;

public sealed record GetPickByIdQuery(Guid PickId) : IQuery<PickResponse>;

public sealed class GetPickByIdQueryValidator : AbstractValidator<GetPickByIdQuery>
{
    public GetPickByIdQueryValidator()
    {
        RuleFor(x => x.PickId).NotEmpty();
    }
}

public sealed class GetPickByIdQueryHandler
    : IRequestHandler<GetPickByIdQuery, Result<PickResponse>>
{
    private readonly IPickRepository _picks;

    public GetPickByIdQueryHandler(IPickRepository picks)
    {
        _picks = picks;
    }

    public async Task<Result<PickResponse>> Handle(GetPickByIdQuery query, CancellationToken ct)
    {
        var pick = await _picks.GetByIdAsync(query.PickId, ct);
        if (pick is null)
        {
            return Result<PickResponse>.Failure(Errors.NotFound("Pick"));
        }

        return Result<PickResponse>.Success(PickResponse.From(pick));
    }
}
