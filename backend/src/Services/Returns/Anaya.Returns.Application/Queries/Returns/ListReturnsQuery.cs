using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Queries.Returns;

/// <summary>
/// Paged return list, filterable by source type, source document, store,
/// customer and status.
/// </summary>
public sealed record ListReturnsQuery(PaginationParams Paging, string? SourceType,
    Guid? SourceId, Guid? StoreId, Guid? CustomerId, string? Status)
    : IQuery<PagedResult<ReturnResponse>>;

public sealed class ListReturnsQueryValidator : AbstractValidator<ListReturnsQuery>
{
    public ListReturnsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SourceType).Must(s => s is null
                or Domain.Return.SourcePosSale or Domain.Return.SourceOrder)
            .WithMessage("SourceType must be POS_SALE or ORDER.");
        RuleFor(x => x.SourceId).NotEmpty().When(x => x.SourceId.HasValue);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.CustomerId).NotEmpty().When(x => x.CustomerId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null || s is Domain.Return.Received
                or Domain.Return.UnderInspection or Domain.Return.Restocked
                or Domain.Return.Exchanged or Domain.Return.Refunded
                or Domain.Return.Disposed or Domain.Return.Closed)
            .WithMessage("Status must be RECEIVED, UNDER_INSPECTION, RESTOCKED, " +
                "EXCHANGED, REFUNDED, DISPOSED or CLOSED.");
    }
}

public sealed class ListReturnsQueryHandler
    : IRequestHandler<ListReturnsQuery, Result<PagedResult<ReturnResponse>>>
{
    private readonly IReturnRepository _returns;

    public ListReturnsQueryHandler(IReturnRepository returns)
    {
        _returns = returns;
    }

    public async Task<Result<PagedResult<ReturnResponse>>> Handle(ListReturnsQuery query,
        CancellationToken ct)
    {
        var page = await _returns.ListAsync(r =>
            (query.SourceType == null || r.SourceType == query.SourceType)
            && (!query.SourceId.HasValue || r.SourceId == query.SourceId.Value)
            && (!query.StoreId.HasValue || r.StoreId == query.StoreId.Value)
            && (!query.CustomerId.HasValue || r.CustomerId == query.CustomerId.Value)
            && (query.Status == null || r.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<ReturnResponse>>.Success(new PagedResult<ReturnResponse>(
            page.Items.Select(ReturnResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
