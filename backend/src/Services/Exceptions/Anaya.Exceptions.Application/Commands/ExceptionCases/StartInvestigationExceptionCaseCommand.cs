using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.ExceptionCases;

/// <summary>
/// Moves an OPEN case to INVESTIGATING. No outbox event — starting an
/// investigation is a working state, not a business event for other services.
/// </summary>
public sealed record StartInvestigationExceptionCaseCommand(Guid ExceptionCaseId)
    : ICommand<ExceptionCaseResponse>;

public sealed class StartInvestigationExceptionCaseCommandValidator
    : AbstractValidator<StartInvestigationExceptionCaseCommand>
{
    public StartInvestigationExceptionCaseCommandValidator()
    {
        RuleFor(x => x.ExceptionCaseId).NotEmpty();
    }
}

public sealed class StartInvestigationExceptionCaseCommandHandler
    : IRequestHandler<StartInvestigationExceptionCaseCommand,
        Result<ExceptionCaseResponse>>
{
    private readonly IExceptionCaseRepository _cases;
    private readonly IUnitOfWork _uow;

    public StartInvestigationExceptionCaseCommandHandler(
        IExceptionCaseRepository cases, IUnitOfWork uow)
    {
        _cases = cases;
        _uow = uow;
    }

    public async Task<Result<ExceptionCaseResponse>> Handle(
        StartInvestigationExceptionCaseCommand cmd, CancellationToken ct)
    {
        var exceptionCase = await _cases.GetByIdAsync(cmd.ExceptionCaseId, ct);
        if (exceptionCase is null)
        {
            return Result<ExceptionCaseResponse>.Failure(
                Errors.NotFound("ExceptionCase"));
        }

        var started = exceptionCase.StartInvestigation();
        if (started.IsFailure)
        {
            return Result<ExceptionCaseResponse>.Failure(started.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ExceptionCaseResponse>.Success(
            ExceptionCaseResponse.From(exceptionCase));
    }
}
