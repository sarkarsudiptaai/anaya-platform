using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ImportJobs;

/// <summary>
/// Fails a PENDING or RUNNING job: → FAILED. Emits <c>ImportJobFailed</c>.
/// </summary>
public sealed record FailImportJobCommand(Guid ImportJobId)
    : ICommand<ImportJobResponse>;

public sealed class FailImportJobCommandValidator
    : AbstractValidator<FailImportJobCommand>
{
    public FailImportJobCommandValidator()
    {
        RuleFor(x => x.ImportJobId).NotEmpty();
    }
}

public sealed class FailImportJobCommandHandler
    : IRequestHandler<FailImportJobCommand, Result<ImportJobResponse>>
{
    private readonly IImportJobRepository _jobs;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public FailImportJobCommandHandler(IImportJobRepository jobs, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _jobs = jobs;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ImportJobResponse>> Handle(
        FailImportJobCommand cmd, CancellationToken ct)
    {
        var job = await _jobs.GetByIdAsync(cmd.ImportJobId, ct);
        if (job is null)
        {
            return Result<ImportJobResponse>.Failure(Errors.NotFound("ImportJob"));
        }

        var failed = job.Fail();
        if (failed.IsFailure)
        {
            return Result<ImportJobResponse>.Failure(failed.Error!);
        }

        await _outbox.AddAsync("ImportJob", job.Id,
            nameof(ImportJobFailed),
            new ImportJobFailed(_tenant.TenantId, job.Id, job.Source,
                job.EntityType, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ImportJobResponse>.Success(ImportJobResponse.From(job));
    }
}
