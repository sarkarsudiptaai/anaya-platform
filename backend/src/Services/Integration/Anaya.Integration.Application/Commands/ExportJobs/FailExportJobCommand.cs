using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ExportJobs;

/// <summary>
/// Fails a PENDING or RUNNING job: → FAILED. Emits <c>ExportJobFailed</c>.
/// </summary>
public sealed record FailExportJobCommand(Guid ExportJobId)
    : ICommand<ExportJobResponse>;

public sealed class FailExportJobCommandValidator
    : AbstractValidator<FailExportJobCommand>
{
    public FailExportJobCommandValidator()
    {
        RuleFor(x => x.ExportJobId).NotEmpty();
    }
}

public sealed class FailExportJobCommandHandler
    : IRequestHandler<FailExportJobCommand, Result<ExportJobResponse>>
{
    private readonly IExportJobRepository _jobs;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public FailExportJobCommandHandler(IExportJobRepository jobs, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _jobs = jobs;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ExportJobResponse>> Handle(
        FailExportJobCommand cmd, CancellationToken ct)
    {
        var job = await _jobs.GetByIdAsync(cmd.ExportJobId, ct);
        if (job is null)
        {
            return Result<ExportJobResponse>.Failure(Errors.NotFound("ExportJob"));
        }

        var failed = job.Fail();
        if (failed.IsFailure)
        {
            return Result<ExportJobResponse>.Failure(failed.Error!);
        }

        await _outbox.AddAsync("ExportJob", job.Id,
            nameof(ExportJobFailed),
            new ExportJobFailed(_tenant.TenantId, job.Id, job.EntityType,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ExportJobResponse>.Success(ExportJobResponse.From(job));
    }
}
