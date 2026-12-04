using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ImportJobs;

/// <summary>
/// Starts a PENDING job: PENDING → RUNNING. Emits <c>ImportJobStarted</c>.
/// </summary>
public sealed record StartImportJobCommand(Guid ImportJobId)
    : ICommand<ImportJobResponse>;

public sealed class StartImportJobCommandValidator
    : AbstractValidator<StartImportJobCommand>
{
    public StartImportJobCommandValidator()
    {
        RuleFor(x => x.ImportJobId).NotEmpty();
    }
}

public sealed class StartImportJobCommandHandler
    : IRequestHandler<StartImportJobCommand, Result<ImportJobResponse>>
{
    private readonly IImportJobRepository _jobs;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public StartImportJobCommandHandler(IImportJobRepository jobs, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _jobs = jobs;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ImportJobResponse>> Handle(
        StartImportJobCommand cmd, CancellationToken ct)
    {
        var job = await _jobs.GetByIdAsync(cmd.ImportJobId, ct);
        if (job is null)
        {
            return Result<ImportJobResponse>.Failure(Errors.NotFound("ImportJob"));
        }

        var started = job.Start();
        if (started.IsFailure)
        {
            return Result<ImportJobResponse>.Failure(started.Error!);
        }

        await _outbox.AddAsync("ImportJob", job.Id,
            nameof(ImportJobStarted),
            new ImportJobStarted(_tenant.TenantId, job.Id, job.Source,
                job.EntityType, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ImportJobResponse>.Success(ImportJobResponse.From(job));
    }
}
