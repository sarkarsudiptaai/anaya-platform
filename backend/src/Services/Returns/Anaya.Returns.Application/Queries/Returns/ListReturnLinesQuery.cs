using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Queries.Returns;

/// <summary>Paged lines of one return.</summary>
public sealed record ListReturnLinesQuery(Guid ReturnId, PaginationParams Paging)
    : IQuery<PagedResult<ReturnLineResponse>>;

public sealed class ListReturnLinesQueryValidator : AbstractValidator<ListReturnLinesQuery>
{
    public ListReturnLinesQueryValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
    }
}

public sealed class ListReturnLinesQueryHandler
    : IRequestHandler<ListReturnLinesQuery, Result<PagedResult<ReturnLineResponse>>>
{
    private readonly IReturnRepository _returns;
    private readonly IReturnLineRepository _lines;

    public ListReturnLinesQueryHandler(IReturnRepository returns, IReturnLineRepository lines)
    {
        _returns = returns;
        _lines = lines;
    }

    public async Task<Result<PagedResult<ReturnLineResponse>>> Handle(
        ListReturnLinesQuery query, CancellationToken ct)
    {
        if (await _returns.GetByIdAsync(query.ReturnId, ct) is null)
        {
            return Result<PagedResult<ReturnLineResponse>>.Failure(Errors.NotFound("Return"));
        }

        var page = await _lines.ListAsync(l => l.ReturnId == query.ReturnId,
            query.Paging, ct);
        return Result<PagedResult<ReturnLineResponse>>.Success(
            new PagedResult<ReturnLineResponse>(
                page.Items.Select(ReturnLineResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
