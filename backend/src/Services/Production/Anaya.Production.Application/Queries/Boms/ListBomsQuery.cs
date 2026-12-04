using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.Boms;

/// <summary>Paged BOM list (lines are not included — use GetById for lines).</summary>
public sealed record ListBomsQuery(PaginationParams Paging, Guid? FgSkuId, int? Version,
    string? Status) : IQuery<PagedResult<BomResponse>>;

public sealed class ListBomsQueryValidator : AbstractValidator<ListBomsQuery>
{
    public ListBomsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.FgSkuId).NotEmpty().When(x => x.FgSkuId.HasValue);
        RuleFor(x => x.Version).GreaterThanOrEqualTo(1).When(x => x.Version.HasValue);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.Bom.Draft or Domain.Bom.Active or Domain.Bom.Archived)
            .WithMessage("Status must be DRAFT, ACTIVE or ARCHIVED.")
            .When(x => x.Status is not null);
    }
}

public sealed class ListBomsQueryHandler : IRequestHandler<ListBomsQuery, Result<PagedResult<BomResponse>>>
{
    private readonly IBomRepository _boms;

    public ListBomsQueryHandler(IBomRepository boms)
    {
        _boms = boms;
    }

    public async Task<Result<PagedResult<BomResponse>>> Handle(ListBomsQuery query, CancellationToken ct)
    {
        var page = await _boms.ListAsync(b =>
            (!query.FgSkuId.HasValue || b.FgSkuId == query.FgSkuId.Value)
            && (!query.Version.HasValue || b.Version == query.Version.Value)
            && (query.Status == null || b.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<BomResponse>>.Success(new PagedResult<BomResponse>(
            page.Items.Select(b => BomResponse.From(b, Array.Empty<Domain.BomLine>())).ToList(),
            page.Page, page.PageSize, page.Total));
    }
}
