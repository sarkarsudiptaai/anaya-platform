using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.Fulfilments;

public sealed record GetFulfilmentByIdQuery(Guid FulfilmentId)
    : IQuery<FulfilmentResponse>;

public sealed class GetFulfilmentByIdQueryValidator
    : AbstractValidator<GetFulfilmentByIdQuery>
{
    public GetFulfilmentByIdQueryValidator()
    {
        RuleFor(x => x.FulfilmentId).NotEmpty();
    }
}

public sealed class GetFulfilmentByIdQueryHandler
    : IRequestHandler<GetFulfilmentByIdQuery, Result<FulfilmentResponse>>
{
    private readonly IFulfilmentRepository _fulfilments;

    public GetFulfilmentByIdQueryHandler(IFulfilmentRepository fulfilments)
    {
        _fulfilments = fulfilments;
    }

    public async Task<Result<FulfilmentResponse>> Handle(GetFulfilmentByIdQuery query,
        CancellationToken ct)
    {
        var fulfilment = await _fulfilments.GetByIdAsync(query.FulfilmentId, ct);
        if (fulfilment is null)
        {
            return Result<FulfilmentResponse>.Failure(Errors.NotFound("Fulfilment"));
        }

        return Result<FulfilmentResponse>.Success(FulfilmentResponse.From(fulfilment));
    }
}
