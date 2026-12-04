using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ImportJobs;

/// <summary>
/// Records progress on a RUNNING job. Processed plus failed rows can
/// never exceed the total once a total is known; the total may be
/// supplied here once it is known. No outbox event — progress is a
/// working state, not a domain event.
/// </summary>
public sealed record UpdateImportJobProgressCommand(Guid ImportJobId,
    UpdateImportJobProgressRequest Request)
    : ICommand<ImportJobResponse>;

public sealed class UpdateImportJobProgressCommandValidator
    : AbstractValidator<UpdateImportJobProgressCommand>
{
    public UpdateImportJobProgressCommandValidator()
    {
        RuleFor(x => x.ImportJobId).NotEmpty();
        RuleFor(x => x.Request.ProcessedRows).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.FailedRows).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.TotalRows).Must(t => t is null || t >= 0)
            .WithMessage("TotalRows cannot be negative.");
    }
}

public sealed class UpdateImportJobProgressCommandHandler
    : IRequestHandler<UpdateImportJobProgressCommand, Result<ImportJobResponse>>
{
    private readonly IImportJobRepository _jobs;
    private readonly IUnitOfWork _uow;

    public UpdateImportJobProgressCommandHandler(IImportJobRepository jobs,
        IUnitOfWork uow)
    {
        _jobs = jobs;
        _uow = uow;
    }

    public async Task<Result<ImportJobResponse>> Handle(
        UpdateImportJobProgressCommand cmd, CancellationToken ct)
    {
        var job = await _jobs.GetByIdAsync(cmd.ImportJobId, ct);
        if (job is null)
        {
            return Result<ImportJobResponse>.Failure(Errors.NotFound("ImportJob"));
        }

        var updated = job.UpdateProgress(cmd.Request.ProcessedRows,
            cmd.Request.FailedRows, cmd.Request.TotalRows);
        if (updated.IsFailure)
        {
            return Result<ImportJobResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ImportJobResponse>.Success(ImportJobResponse.From(job));
    }
}
