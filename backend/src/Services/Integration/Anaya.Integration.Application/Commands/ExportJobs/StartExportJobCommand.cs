using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ExportJobs;

/// <summary>
/// Starts a PENDING job: PENDING → RUNNING. Emits <c>ExportJobStarted</c>.
/// </summary>
public sealed record StartExportJobCommand(Guid ExportJobId)
    : ICommand<ExportJobResponse>;

public sealed class StartExportJobCommandValidator
    : AbstractValidator<StartExportJobCommand>
{
    public StartExportJobCommandValidator()
    {
        RuleFor(x => x.ExportJobId).NotEmpty();
    }
}

public sealed class StartExportJobCommandHandler
    : IRequestHandler<StartExportJobCommand, Result<ExportJobResponse>>
{
    private readonly IExportJobRepository _jobs;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public StartExportJobCommandHandler(IExportJobRepository jobs, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _jobs = jobs;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ExportJobResponse>> Handle(
        StartExportJobCommand cmd, CancellationToken ct)
    {
        var job = await _jobs.GetByIdAsync(cmd.ExportJobId, ct);
        if (job is null)
        {
            return Result<ExportJobResponse>.Failure(Errors.NotFound("ExportJob"));
        }

        var started = job.Start();
        if (started.IsFailure)
        {
            return Result<ExportJobResponse>.Failure(started.Error!);
        }

        await _outbox.AddAsync("ExportJob", job.Id,
            nameof(ExportJobStarted),
            new ExportJobStarted(_tenant.TenantId, job.Id, job.EntityType,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ExportJobResponse>.Success(ExportJobResponse.From(job));
    }
}
