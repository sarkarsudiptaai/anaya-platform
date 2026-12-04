using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ExportJobs;

/// <summary>
/// Completes a RUNNING job: RUNNING → COMPLETED, recording where the file
/// ended up. FileLocation is required — a completed export without a file
/// location is meaningless. Emits <c>ExportJobCompleted</c>.
/// </summary>
public sealed record CompleteExportJobCommand(Guid ExportJobId,
    CompleteExportJobRequest Request)
    : ICommand<ExportJobResponse>;

public sealed class CompleteExportJobCommandValidator
    : AbstractValidator<CompleteExportJobCommand>
{
    public CompleteExportJobCommandValidator()
    {
        RuleFor(x => x.ExportJobId).NotEmpty();
        RuleFor(x => x.Request.FileLocation).NotEmpty().MaximumLength(1024);
    }
}

public sealed class CompleteExportJobCommandHandler
    : IRequestHandler<CompleteExportJobCommand, Result<ExportJobResponse>>
{
    private readonly IExportJobRepository _jobs;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CompleteExportJobCommandHandler(IExportJobRepository jobs, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _jobs = jobs;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ExportJobResponse>> Handle(
        CompleteExportJobCommand cmd, CancellationToken ct)
    {
        var job = await _jobs.GetByIdAsync(cmd.ExportJobId, ct);
        if (job is null)
        {
            return Result<ExportJobResponse>.Failure(Errors.NotFound("ExportJob"));
        }

        var completed = job.Complete(cmd.Request.FileLocation);
        if (completed.IsFailure)
        {
            return Result<ExportJobResponse>.Failure(completed.Error!);
        }

        await _outbox.AddAsync("ExportJob", job.Id,
            nameof(ExportJobCompleted),
            new ExportJobCompleted(_tenant.TenantId, job.Id, job.EntityType,
                job.FileLocation, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ExportJobResponse>.Success(ExportJobResponse.From(job));
    }
}
