using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ImportJobs;

/// <summary>
/// Completes a RUNNING job: RUNNING → COMPLETED. Emits
/// <c>ImportJobCompleted</c>, carrying the final row counts so a
/// downstream consumer can read them without a follow-up read.
/// </summary>
public sealed record CompleteImportJobCommand(Guid ImportJobId)
    : ICommand<ImportJobResponse>;

public sealed class CompleteImportJobCommandValidator
    : AbstractValidator<CompleteImportJobCommand>
{
    public CompleteImportJobCommandValidator()
    {
        RuleFor(x => x.ImportJobId).NotEmpty();
    }
}

public sealed class CompleteImportJobCommandHandler
    : IRequestHandler<CompleteImportJobCommand, Result<ImportJobResponse>>
{
    private readonly IImportJobRepository _jobs;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CompleteImportJobCommandHandler(IImportJobRepository jobs, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _jobs = jobs;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ImportJobResponse>> Handle(
        CompleteImportJobCommand cmd, CancellationToken ct)
    {
        var job = await _jobs.GetByIdAsync(cmd.ImportJobId, ct);
        if (job is null)
        {
            return Result<ImportJobResponse>.Failure(Errors.NotFound("ImportJob"));
        }

        var completed = job.Complete();
        if (completed.IsFailure)
        {
            return Result<ImportJobResponse>.Failure(completed.Error!);
        }

        await _outbox.AddAsync("ImportJob", job.Id,
            nameof(ImportJobCompleted),
            new ImportJobCompleted(_tenant.TenantId, job.Id, job.Source,
                job.EntityType, job.ProcessedRows, job.FailedRows,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ImportJobResponse>.Success(ImportJobResponse.From(job));
    }
}
