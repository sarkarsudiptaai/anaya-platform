using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.ExceptionCases;

/// <summary>
/// Names who works an OPEN or INVESTIGATING case (re-assignment allowed
/// while the case is being worked). Emits <c>ExceptionCaseAssigned</c>.
/// </summary>
public sealed record AssignExceptionCaseCommand(Guid ExceptionCaseId,
    AssignExceptionCaseRequest Request)
    : ICommand<ExceptionCaseResponse>;

public sealed class AssignExceptionCaseCommandValidator
    : AbstractValidator<AssignExceptionCaseCommand>
{
    public AssignExceptionCaseCommandValidator()
    {
        RuleFor(x => x.ExceptionCaseId).NotEmpty();
        RuleFor(x => x.Request.AssignedTo).NotEmpty();
    }
}

public sealed class AssignExceptionCaseCommandHandler
    : IRequestHandler<AssignExceptionCaseCommand, Result<ExceptionCaseResponse>>
{
    private readonly IExceptionCaseRepository _cases;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public AssignExceptionCaseCommandHandler(IExceptionCaseRepository cases,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _cases = cases;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ExceptionCaseResponse>> Handle(
        AssignExceptionCaseCommand cmd, CancellationToken ct)
    {
        var exceptionCase = await _cases.GetByIdAsync(cmd.ExceptionCaseId, ct);
        if (exceptionCase is null)
        {
            return Result<ExceptionCaseResponse>.Failure(
                Errors.NotFound("ExceptionCase"));
        }

        var assigned = exceptionCase.Assign(cmd.Request.AssignedTo);
        if (assigned.IsFailure)
        {
            return Result<ExceptionCaseResponse>.Failure(assigned.Error!);
        }

        await _outbox.AddAsync("ExceptionCase", exceptionCase.Id,
            nameof(ExceptionCaseAssigned),
            new ExceptionCaseAssigned(_tenant.TenantId, exceptionCase.Id,
                exceptionCase.CaseNumber, exceptionCase.AssignedTo!.Value,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ExceptionCaseResponse>.Success(
            ExceptionCaseResponse.From(exceptionCase));
    }
}
