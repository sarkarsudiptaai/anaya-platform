using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.ExceptionCases;

/// <summary>
/// Resolves an OPEN or INVESTIGATING case. Emits <c>ExceptionCaseResolved</c>.
/// </summary>
public sealed record ResolveExceptionCaseCommand(Guid ExceptionCaseId)
    : ICommand<ExceptionCaseResponse>;

public sealed class ResolveExceptionCaseCommandValidator
    : AbstractValidator<ResolveExceptionCaseCommand>
{
    public ResolveExceptionCaseCommandValidator()
    {
        RuleFor(x => x.ExceptionCaseId).NotEmpty();
    }
}

public sealed class ResolveExceptionCaseCommandHandler
    : IRequestHandler<ResolveExceptionCaseCommand, Result<ExceptionCaseResponse>>
{
    private readonly IExceptionCaseRepository _cases;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public ResolveExceptionCaseCommandHandler(IExceptionCaseRepository cases,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _cases = cases;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ExceptionCaseResponse>> Handle(
        ResolveExceptionCaseCommand cmd, CancellationToken ct)
    {
        var exceptionCase = await _cases.GetByIdAsync(cmd.ExceptionCaseId, ct);
        if (exceptionCase is null)
        {
            return Result<ExceptionCaseResponse>.Failure(
                Errors.NotFound("ExceptionCase"));
        }

        var resolved = exceptionCase.Resolve();
        if (resolved.IsFailure)
        {
            return Result<ExceptionCaseResponse>.Failure(resolved.Error!);
        }

        await _outbox.AddAsync("ExceptionCase", exceptionCase.Id,
            nameof(ExceptionCaseResolved),
            new ExceptionCaseResolved(_tenant.TenantId, exceptionCase.Id,
                exceptionCase.CaseNumber, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<ExceptionCaseResponse>.Success(
            ExceptionCaseResponse.From(exceptionCase));
    }
}
