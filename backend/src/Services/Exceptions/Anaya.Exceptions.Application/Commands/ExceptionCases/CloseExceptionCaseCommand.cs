using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.ExceptionCases;

/// <summary>
/// Closes a RESOLVED case (records ClosedAt, terminal). Emits
/// <c>ExceptionCaseClosed</c>.
/// </summary>
public sealed record CloseExceptionCaseCommand(Guid ExceptionCaseId)
    : ICommand<ExceptionCaseResponse>;

public sealed class CloseExceptionCaseCommandValidator
    : AbstractValidator<CloseExceptionCaseCommand>
{
    public CloseExceptionCaseCommandValidator()
    {
        RuleFor(x => x.ExceptionCaseId).NotEmpty();
    }
}

public sealed class CloseExceptionCaseCommandHandler
    : IRequestHandler<CloseExceptionCaseCommand, Result<ExceptionCaseResponse>>
{
    private readonly IExceptionCaseRepository _cases;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CloseExceptionCaseCommandHandler(IExceptionCaseRepository cases,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _cases = cases;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ExceptionCaseResponse>> Handle(
        CloseExceptionCaseCommand cmd, CancellationToken ct)
    {
        var exceptionCase = await _cases.GetByIdAsync(cmd.ExceptionCaseId, ct);
        if (exceptionCase is null)
        {
            return Result<ExceptionCaseResponse>.Failure(
                Errors.NotFound("ExceptionCase"));
        }

        var closed = exceptionCase.Close();
        if (closed.IsFailure)
        {
            return Result<ExceptionCaseResponse>.Failure(closed.Error!);
        }

        await _outbox.AddAsync("ExceptionCase", exceptionCase.Id,
            nameof(ExceptionCaseClosed),
            new ExceptionCaseClosed(_tenant.TenantId, exceptionCase.Id,
                exceptionCase.CaseNumber, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ExceptionCaseResponse>.Success(
            ExceptionCaseResponse.From(exceptionCase));
    }
}
