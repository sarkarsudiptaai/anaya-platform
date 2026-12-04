using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.ExportJobs;

/// <summary>
/// Paged export-job list, filterable by entity type and status.
/// </summary>
public sealed record ListExportJobsQuery(PaginationParams Paging,
    string? EntityType, string? Status)
    : IQuery<PagedResult<ExportJobResponse>>;

public sealed class ListExportJobsQueryValidator
    : AbstractValidator<ListExportJobsQuery>
{
    public ListExportJobsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.ExportJob.Pending or Domain.ExportJob.Running
                or Domain.ExportJob.Completed or Domain.ExportJob.Failed)
            .WithMessage("Status must be PENDING, RUNNING, COMPLETED or FAILED.");
    }
}

public sealed class ListExportJobsQueryHandler
    : IRequestHandler<ListExportJobsQuery, Result<PagedResult<ExportJobResponse>>>
{
    private readonly IExportJobRepository _jobs;

    public ListExportJobsQueryHandler(IExportJobRepository jobs)
    {
        _jobs = jobs;
    }

    public async Task<Result<PagedResult<ExportJobResponse>>> Handle(
        ListExportJobsQuery query, CancellationToken ct)
    {
        var page = await _jobs.ListAsync(j =>
            (query.EntityType == null || j.EntityType == query.EntityType)
            && (query.Status == null || j.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<ExportJobResponse>>.Success(
            new PagedResult<ExportJobResponse>(
                page.Items.Select(ExportJobResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
