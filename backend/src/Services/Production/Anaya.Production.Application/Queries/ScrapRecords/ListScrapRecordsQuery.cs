using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.ScrapRecords;

/// <summary>Paged scrap records, filterable by work order, SKU or reason code.</summary>
public sealed record ListScrapRecordsQuery(PaginationParams Paging, Guid? WoId,
    Guid? SkuId, string? ReasonCode) : IQuery<PagedResult<ScrapRecordResponse>>;

public sealed class ListScrapRecordsQueryValidator : AbstractValidator<ListScrapRecordsQuery>
{
    public ListScrapRecordsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.WoId).NotEmpty().When(x => x.WoId.HasValue);
        RuleFor(x => x.SkuId).NotEmpty().When(x => x.SkuId.HasValue);
        RuleFor(x => x.ReasonCode).MaximumLength(64).When(x => x.ReasonCode is not null);
    }
}

public sealed class ListScrapRecordsQueryHandler : IRequestHandler<ListScrapRecordsQuery, Result<PagedResult<ScrapRecordResponse>>>
{
    private readonly IScrapRecordRepository _scrap;

    public ListScrapRecordsQueryHandler(IScrapRecordRepository scrap)
    {
        _scrap = scrap;
    }

    public async Task<Result<PagedResult<ScrapRecordResponse>>> Handle(ListScrapRecordsQuery query, CancellationToken ct)
    {
        var page = await _scrap.ListAsync(s =>
            (!query.WoId.HasValue || s.WoId == query.WoId.Value)
            && (!query.SkuId.HasValue || s.SkuId == query.SkuId.Value)
            && (query.ReasonCode == null || s.ReasonCode == query.ReasonCode),
            query.Paging, ct);
        return Result<PagedResult<ScrapRecordResponse>>.Success(new PagedResult<ScrapRecordResponse>(
            page.Items.Select(ScrapRecordResponse.From).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
