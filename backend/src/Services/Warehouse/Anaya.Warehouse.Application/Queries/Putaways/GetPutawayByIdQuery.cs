using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Queries.Putaways;

public sealed record GetPutawayByIdQuery(Guid PutawayId) : IQuery<PutawayResponse>;

public sealed class GetPutawayByIdQueryValidator : AbstractValidator<GetPutawayByIdQuery>
{
    public GetPutawayByIdQueryValidator()
    {
        RuleFor(x => x.PutawayId).NotEmpty();
    }
}

public sealed class GetPutawayByIdQueryHandler
    : IRequestHandler<GetPutawayByIdQuery, Result<PutawayResponse>>
{
    private readonly IPutawayRepository _putaways;

    public GetPutawayByIdQueryHandler(IPutawayRepository putaways)
    {
        _putaways = putaways;
    }

    public async Task<Result<PutawayResponse>> Handle(GetPutawayByIdQuery query,
        CancellationToken ct)
    {
        var putaway = await _putaways.GetByIdAsync(query.PutawayId, ct);
        if (putaway is null)
        {
            return Result<PutawayResponse>.Failure(Errors.NotFound("Putaway"));
        }

        return Result<PutawayResponse>.Success(PutawayResponse.From(putaway));
    }
}
