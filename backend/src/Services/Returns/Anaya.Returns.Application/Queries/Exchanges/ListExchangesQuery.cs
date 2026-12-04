using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Queries.Exchanges;

/// <summary>Paged exchanges of one return.</summary>
public sealed record ListExchangesQuery(Guid ReturnId, PaginationParams Paging)
    : IQuery<PagedResult<ExchangeResponse>>;

public sealed class ListExchangesQueryValidator : AbstractValidator<ListExchangesQuery>
{
    public ListExchangesQueryValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListExchangesQueryHandler
    : IRequestHandler<ListExchangesQuery, Result<PagedResult<ExchangeResponse>>>
{
    private readonly IReturnRepository _returns;
    private readonly IExchangeRepository _exchanges;

    public ListExchangesQueryHandler(IReturnRepository returns,
        IExchangeRepository exchanges)
    {
        _returns = returns;
        _exchanges = exchanges;
    }

    public async Task<Result<PagedResult<ExchangeResponse>>> Handle(
        ListExchangesQuery query, CancellationToken ct)
    {
        if (await _returns.GetByIdAsync(query.ReturnId, ct) is null)
        {
            return Result<PagedResult<ExchangeResponse>>.Failure(Errors.NotFound("Return"));
        }

        var page = await _exchanges.ListAsync(e => e.ReturnId == query.ReturnId,
            query.Paging, ct);
        return Result<PagedResult<ExchangeResponse>>.Success(
            new PagedResult<ExchangeResponse>(
                page.Items.Select(ExchangeResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
