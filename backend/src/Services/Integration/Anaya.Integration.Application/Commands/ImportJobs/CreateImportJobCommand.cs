using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ImportJobs;

/// <summary>
/// Opens a bulk import job, PENDING. This service only TRACKS the job —
/// it does not move the file or apply its rows; the file movement itself
/// is a future vendor implementation. No outbox event on creation — the
/// job starting is the business event.
/// </summary>
public sealed record CreateImportJobCommand(CreateImportJobRequest Request)
    : ICommand<ImportJobResponse>;

public sealed class CreateImportJobCommandValidator
    : AbstractValidator<CreateImportJobCommand>
{
    public CreateImportJobCommandValidator()
    {
        RuleFor(x => x.Request.Source).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Request.EntityType).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Request.TotalRows).GreaterThanOrEqualTo(0);
    }
}

public sealed class CreateImportJobCommandHandler
    : IRequestHandler<CreateImportJobCommand, Result<ImportJobResponse>>
{
    private readonly IImportJobRepository _jobs;
    private readonly IUnitOfWork _uow;

    public CreateImportJobCommandHandler(IImportJobRepository jobs, IUnitOfWork uow)
    {
        _jobs = jobs;
        _uow = uow;
    }

    public async Task<Result<ImportJobResponse>> Handle(
        CreateImportJobCommand cmd, CancellationToken ct)
    {
        var created = Domain.ImportJob.Create(cmd.Request.Source,
            cmd.Request.EntityType, cmd.Request.TotalRows);
        if (created.IsFailure)
        {
            return Result<ImportJobResponse>.Failure(created.Error!);
        }

        var job = created.Value!;
        _jobs.Add(job);
        await _uow.SaveChangesAsync(ct);
        return Result<ImportJobResponse>.Success(ImportJobResponse.From(job));
    }
}
