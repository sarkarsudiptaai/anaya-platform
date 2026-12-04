using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.Fulfilments;

/// <summary>Paged lines of one fulfilment.</summary>
public sealed record ListFulfilmentLinesQuery(Guid FulfilmentId, PaginationParams Paging)
    : IQuery<PagedResult<FulfilmentLineResponse>>;

public sealed class ListFulfilmentLinesQueryValidator
    : AbstractValidator<ListFulfilmentLinesQuery>
{
    public ListFulfilmentLinesQueryValidator()
    {
        RuleFor(x => x.FulfilmentId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListFulfilmentLinesQueryHandler
    : IRequestHandler<ListFulfilmentLinesQuery, Result<PagedResult<FulfilmentLineResponse>>>
{
    private readonly IFulfilmentRepository _fulfilments;
    private readonly IFulfilmentLineRepository _lines;

    public ListFulfilmentLinesQueryHandler(IFulfilmentRepository fulfilments,
        IFulfilmentLineRepository lines)
    {
        _fulfilments = fulfilments;
        _lines = lines;
    }

    public async Task<Result<PagedResult<FulfilmentLineResponse>>> Handle(
        ListFulfilmentLinesQuery query, CancellationToken ct)
    {
        if (await _fulfilments.GetByIdAsync(query.FulfilmentId, ct) is null)
        {
            return Result<PagedResult<FulfilmentLineResponse>>.Failure(
                Errors.NotFound("Fulfilment"));
        }

        var page = await _lines.ListAsync(l => l.FulfilmentId == query.FulfilmentId,
            query.Paging, ct);
        return Result<PagedResult<FulfilmentLineResponse>>.Success(
            new PagedResult<FulfilmentLineResponse>(
                page.Items.Select(FulfilmentLineResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
