using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.ExportJobs;

public sealed record GetExportJobByIdQuery(Guid ExportJobId)
    : IQuery<ExportJobResponse>;

public sealed class GetExportJobByIdQueryValidator
    : AbstractValidator<GetExportJobByIdQuery>
{
    public GetExportJobByIdQueryValidator()
    {
        RuleFor(x => x.ExportJobId).NotEmpty();
    }
}

public sealed class GetExportJobByIdQueryHandler
    : IRequestHandler<GetExportJobByIdQuery, Result<ExportJobResponse>>
{
    private readonly IExportJobRepository _jobs;

    public GetExportJobByIdQueryHandler(IExportJobRepository jobs)
    {
        _jobs = jobs;
    }

    public async Task<Result<ExportJobResponse>> Handle(
        GetExportJobByIdQuery query, CancellationToken ct)
    {
        var job = await _jobs.GetByIdAsync(query.ExportJobId, ct);
        if (job is null)
        {
            return Result<ExportJobResponse>.Failure(Errors.NotFound("ExportJob"));
        }

        return Result<ExportJobResponse>.Success(ExportJobResponse.From(job));
    }
}
