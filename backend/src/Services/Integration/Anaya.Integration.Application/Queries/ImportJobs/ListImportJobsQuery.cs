using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.ImportJobs;

/// <summary>
/// Paged import-job list, filterable by source, entity type and status.
/// </summary>
public sealed record ListImportJobsQuery(PaginationParams Paging,
    string? Source, string? EntityType, string? Status)
    : IQuery<PagedResult<ImportJobResponse>>;

public sealed class ListImportJobsQueryValidator
    : AbstractValidator<ListImportJobsQuery>
{
    public ListImportJobsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.ImportJob.Pending or Domain.ImportJob.Running
                or Domain.ImportJob.Completed or Domain.ImportJob.Failed)
            .WithMessage("Status must be PENDING, RUNNING, COMPLETED or FAILED.");
    }
}

public sealed class ListImportJobsQueryHandler
    : IRequestHandler<ListImportJobsQuery, Result<PagedResult<ImportJobResponse>>>
{
    private readonly IImportJobRepository _jobs;

    public ListImportJobsQueryHandler(IImportJobRepository jobs)
    {
        _jobs = jobs;
    }

    public async Task<Result<PagedResult<ImportJobResponse>>> Handle(
        ListImportJobsQuery query, CancellationToken ct)
    {
        var page = await _jobs.ListAsync(j =>
            (query.Source == null || j.Source == query.Source)
            && (query.EntityType == null || j.EntityType == query.EntityType)
            && (query.Status == null || j.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<ImportJobResponse>>.Success(
            new PagedResult<ImportJobResponse>(
                page.Items.Select(ImportJobResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
