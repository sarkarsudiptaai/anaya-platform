using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Queries.Exchanges;

/// <summary>One exchange by id.</summary>
public sealed record GetExchangeByIdQuery(Guid ExchangeId) : IQuery<ExchangeResponse>;

public sealed class GetExchangeByIdQueryValidator : AbstractValidator<GetExchangeByIdQuery>
{
    public GetExchangeByIdQueryValidator()
    {
        RuleFor(x => x.ExchangeId).NotEmpty();
    }
}

public sealed class GetExchangeByIdQueryHandler
    : IRequestHandler<GetExchangeByIdQuery, Result<ExchangeResponse>>
{
    private readonly IExchangeRepository _exchanges;

    public GetExchangeByIdQueryHandler(IExchangeRepository exchanges)
    {
        _exchanges = exchanges;
    }

    public async Task<Result<ExchangeResponse>> Handle(GetExchangeByIdQuery query,
        CancellationToken ct)
    {
        var exchange = await _exchanges.GetByIdAsync(query.ExchangeId, ct);
        if (exchange is null)
        {
            return Result<ExchangeResponse>.Failure(Errors.NotFound("Exchange"));
        }

        return Result<ExchangeResponse>.Success(ExchangeResponse.From(exchange));
    }
}
