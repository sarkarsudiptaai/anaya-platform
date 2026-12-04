using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.DaySessions;

/// <summary>Paged day-session list, filterable by store, till and status.</summary>
public sealed record ListDaySessionsQuery(PaginationParams Paging, Guid? StoreId,
    Guid? TillId, string? Status) : IQuery<PagedResult<DaySessionResponse>>;

public sealed class ListDaySessionsQueryValidator : AbstractValidator<ListDaySessionsQuery>
{
    public ListDaySessionsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.StoreId).NotEmpty().When(x => x.StoreId.HasValue);
        RuleFor(x => x.TillId).NotEmpty().When(x => x.TillId.HasValue);
        RuleFor(x => x.Status).Must(s => s is null || s is Domain.DaySession.Open
                or Domain.DaySession.Closed)
            .WithMessage("Status must be OPEN or CLOSED.");
    }
}

public sealed class ListDaySessionsQueryHandler
    : IRequestHandler<ListDaySessionsQuery, Result<PagedResult<DaySessionResponse>>>
{
    private readonly IDaySessionRepository _sessions;

    public ListDaySessionsQueryHandler(IDaySessionRepository sessions)
    {
        _sessions = sessions;
    }

    public async Task<Result<PagedResult<DaySessionResponse>>> Handle(ListDaySessionsQuery query,
        CancellationToken ct)
    {
        var page = await _sessions.ListAsync(s =>
            (!query.StoreId.HasValue || s.StoreId == query.StoreId.Value)
            && (!query.TillId.HasValue || s.TillId == query.TillId.Value)
            && (query.Status == null || s.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<DaySessionResponse>>.Success(
            new PagedResult<DaySessionResponse>(
                page.Items.Select(DaySessionResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
