using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ExportJobs;

/// <summary>
/// Opens a bulk export job, PENDING. This service only TRACKS the job —
/// it does not write the file; the file movement itself is a future
/// vendor implementation. No outbox event on creation — the job starting
/// is the business event.
/// </summary>
public sealed record CreateExportJobCommand(CreateExportJobRequest Request)
    : ICommand<ExportJobResponse>;

public sealed class CreateExportJobCommandValidator
    : AbstractValidator<CreateExportJobCommand>
{
    public CreateExportJobCommandValidator()
    {
        RuleFor(x => x.Request.EntityType).NotEmpty().MaximumLength(128);
    }
}

public sealed class CreateExportJobCommandHandler
    : IRequestHandler<CreateExportJobCommand, Result<ExportJobResponse>>
{
    private readonly IExportJobRepository _jobs;
    private readonly IUnitOfWork _uow;

    public CreateExportJobCommandHandler(IExportJobRepository jobs, IUnitOfWork uow)
    {
        _jobs = jobs;
        _uow = uow;
    }

    public async Task<Result<ExportJobResponse>> Handle(
        CreateExportJobCommand cmd, CancellationToken ct)
    {
        var created = Domain.ExportJob.Create(cmd.Request.EntityType);
        if (created.IsFailure)
        {
            return Result<ExportJobResponse>.Failure(created.Error!);
        }

        var job = created.Value!;
        _jobs.Add(job);
        await _uow.SaveChangesAsync(ct);
        return Result<ExportJobResponse>.Success(ExportJobResponse.From(job));
    }
}
