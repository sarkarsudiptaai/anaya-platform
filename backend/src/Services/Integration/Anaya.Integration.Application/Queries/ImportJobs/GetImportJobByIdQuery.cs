using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.ImportJobs;

public sealed record GetImportJobByIdQuery(Guid ImportJobId)
    : IQuery<ImportJobResponse>;

public sealed class GetImportJobByIdQueryValidator
    : AbstractValidator<GetImportJobByIdQuery>
{
    public GetImportJobByIdQueryValidator()
    {
        RuleFor(x => x.ImportJobId).NotEmpty();
    }
}

public sealed class GetImportJobByIdQueryHandler
    : IRequestHandler<GetImportJobByIdQuery, Result<ImportJobResponse>>
{
    private readonly IImportJobRepository _jobs;

    public GetImportJobByIdQueryHandler(IImportJobRepository jobs)
    {
        _jobs = jobs;
    }

    public async Task<Result<ImportJobResponse>> Handle(
        GetImportJobByIdQuery query, CancellationToken ct)
    {
        var job = await _jobs.GetByIdAsync(query.ImportJobId, ct);
        if (job is null)
        {
            return Result<ImportJobResponse>.Failure(Errors.NotFound("ImportJob"));
        }

        return Result<ImportJobResponse>.Success(ImportJobResponse.From(job));
    }
}
