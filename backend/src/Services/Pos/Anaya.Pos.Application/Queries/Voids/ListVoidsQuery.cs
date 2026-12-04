using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.Voids;

/// <summary>Paged void list, filterable by the sale that was voided.</summary>
public sealed record ListVoidsQuery(PaginationParams Paging, Guid? SaleId)
    : IQuery<PagedResult<VoidResponse>>;

public sealed class ListVoidsQueryValidator : AbstractValidator<ListVoidsQuery>
{
    public ListVoidsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SaleId).NotEmpty().When(x => x.SaleId.HasValue);
    }
}

public sealed class ListVoidsQueryHandler
    : IRequestHandler<ListVoidsQuery, Result<PagedResult<VoidResponse>>>
{
    private readonly IVoidRepository _voids;

    public ListVoidsQueryHandler(IVoidRepository voids)
    {
        _voids = voids;
    }

    public async Task<Result<PagedResult<VoidResponse>>> Handle(ListVoidsQuery query,
        CancellationToken ct)
    {
        var page = await _voids.ListAsync(v =>
            (!query.SaleId.HasValue || v.SaleId == query.SaleId.Value),
            query.Paging, ct);
        return Result<PagedResult<VoidResponse>>.Success(new PagedResult<VoidResponse>(
            page.Items.Select(VoidResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
