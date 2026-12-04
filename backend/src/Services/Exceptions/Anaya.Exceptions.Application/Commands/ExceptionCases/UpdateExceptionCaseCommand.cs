using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.ExceptionCases;

/// <summary>
/// Updates the title of an OPEN or INVESTIGATING case. No outbox event —
/// a title edit is a working-record change, not a business event for other
/// services.
/// </summary>
public sealed record UpdateExceptionCaseCommand(Guid ExceptionCaseId,
    UpdateExceptionCaseRequest Request)
    : ICommand<ExceptionCaseResponse>;

public sealed class UpdateExceptionCaseCommandValidator
    : AbstractValidator<UpdateExceptionCaseCommand>
{
    public UpdateExceptionCaseCommandValidator()
    {
        RuleFor(x => x.ExceptionCaseId).NotEmpty();
        RuleFor(x => x.Request.Title).NotEmpty().MaximumLength(256);
    }
}

public sealed class UpdateExceptionCaseCommandHandler
    : IRequestHandler<UpdateExceptionCaseCommand, Result<ExceptionCaseResponse>>
{
    private readonly IExceptionCaseRepository _cases;
    private readonly IUnitOfWork _uow;

    public UpdateExceptionCaseCommandHandler(IExceptionCaseRepository cases,
        IUnitOfWork uow)
    {
        _cases = cases;
        _uow = uow;
    }

    public async Task<Result<ExceptionCaseResponse>> Handle(
        UpdateExceptionCaseCommand cmd, CancellationToken ct)
    {
        var exceptionCase = await _cases.GetByIdAsync(cmd.ExceptionCaseId, ct);
        if (exceptionCase is null)
        {
            return Result<ExceptionCaseResponse>.Failure(
                Errors.NotFound("ExceptionCase"));
        }

        var updated = exceptionCase.Update(cmd.Request.Title);
        if (updated.IsFailure)
        {
            return Result<ExceptionCaseResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ExceptionCaseResponse>.Success(
            ExceptionCaseResponse.From(exceptionCase));
    }
}
