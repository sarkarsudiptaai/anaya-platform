using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.ExceptionCases;

/// <summary>
/// Deletes an OPEN case, before anyone has worked it. A case that has
/// been investigated, resolved or closed is history and is never deleted — 409.
/// </summary>
public sealed record DeleteExceptionCaseCommand(Guid ExceptionCaseId) : ICommand;

public sealed class DeleteExceptionCaseCommandValidator
    : AbstractValidator<DeleteExceptionCaseCommand>
{
    public DeleteExceptionCaseCommandValidator()
    {
        RuleFor(x => x.ExceptionCaseId).NotEmpty();
    }
}

public sealed class DeleteExceptionCaseCommandHandler
    : IRequestHandler<DeleteExceptionCaseCommand, Result>
{
    private readonly IExceptionCaseRepository _cases;
    private readonly IUnitOfWork _uow;

    public DeleteExceptionCaseCommandHandler(IExceptionCaseRepository cases,
        IUnitOfWork uow)
    {
        _cases = cases;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteExceptionCaseCommand cmd,
        CancellationToken ct)
    {
        var exceptionCase = await _cases.GetByIdAsync(cmd.ExceptionCaseId, ct);
        if (exceptionCase is null)
        {
            return Result.Failure(Errors.NotFound("ExceptionCase"));
        }

        if (exceptionCase.Status != Domain.ExceptionCase.Open)
        {
            return Result.Failure(Errors.Conflict(
                "Only an OPEN case can be deleted."));
        }

        _cases.Remove(exceptionCase);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
