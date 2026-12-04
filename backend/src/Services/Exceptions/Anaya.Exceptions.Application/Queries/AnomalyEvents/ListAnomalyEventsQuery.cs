using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.AnomalyEvents;

/// <summary>
/// Paged anomaly list, filterable by rule code, entity type/id, severity and status.
/// </summary>
public sealed record ListAnomalyEventsQuery(PaginationParams Paging,
    string? RuleCode, string? EntityType, Guid? EntityId, string? Severity,
    string? Status)
    : IQuery<PagedResult<AnomalyEventResponse>>;

public sealed class ListAnomalyEventsQueryValidator
    : AbstractValidator<ListAnomalyEventsQuery>
{
    public ListAnomalyEventsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Severity).Must(s => s is null
                or Domain.AnomalyEvent.Low or Domain.AnomalyEvent.Medium
                or Domain.AnomalyEvent.High or Domain.AnomalyEvent.Critical)
            .WithMessage("Severity must be LOW, MEDIUM, HIGH or CRITICAL.");
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.AnomalyEvent.Open or Domain.AnomalyEvent.Investigating
                or Domain.AnomalyEvent.Resolved or Domain.AnomalyEvent.Dismissed)
            .WithMessage("Status must be OPEN, INVESTIGATING, RESOLVED or DISMISSED.");
    }
}

public sealed class ListAnomalyEventsQueryHandler
    : IRequestHandler<ListAnomalyEventsQuery,
        Result<PagedResult<AnomalyEventResponse>>>
{
    private readonly IAnomalyEventRepository _anomalies;

    public ListAnomalyEventsQueryHandler(IAnomalyEventRepository anomalies)
    {
        _anomalies = anomalies;
    }

    public async Task<Result<PagedResult<AnomalyEventResponse>>> Handle(
        ListAnomalyEventsQuery query, CancellationToken ct)
    {
        var page = await _anomalies.ListAsync(a =>
            (query.RuleCode == null || a.RuleCode == query.RuleCode)
            && (query.EntityType == null || a.EntityType == query.EntityType)
            && (query.EntityId == null || a.EntityId == query.EntityId)
            && (query.Severity == null || a.Severity == query.Severity)
            && (query.Status == null || a.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<AnomalyEventResponse>>.Success(
            new PagedResult<AnomalyEventResponse>(
                page.Items.Select(AnomalyEventResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
