using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Exceptions.Application.Commands.ExceptionCases;

/// <summary>
/// Opens a human-owned case from an anomaly or a failure. The case number
/// is client-supplied and unique per tenant (409 on a duplicate, with a
/// 23505 race fallback). Emits <c>ExceptionCaseOpened</c>.
/// </summary>
public sealed record CreateExceptionCaseCommand(CreateExceptionCaseRequest Request)
    : ICommand<ExceptionCaseResponse>;

public sealed class CreateExceptionCaseCommandValidator
    : AbstractValidator<CreateExceptionCaseCommand>
{
    public CreateExceptionCaseCommandValidator()
    {
        RuleFor(x => x.Request.CaseNumber).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.SourceType).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.SourceId).NotEmpty();
        RuleFor(x => x.Request.Title).NotEmpty().MaximumLength(256);
        RuleFor(x => x.Request.AssignedTo).Must(id => id is null || id != Guid.Empty)
            .WithMessage("AssignedTo must be empty or a valid id.");
    }
}

public sealed class CreateExceptionCaseCommandHandler
    : IRequestHandler<CreateExceptionCaseCommand, Result<ExceptionCaseResponse>>
{
    private readonly IExceptionCaseRepository _cases;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateExceptionCaseCommandHandler(IExceptionCaseRepository cases,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _cases = cases;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ExceptionCaseResponse>> Handle(
        CreateExceptionCaseCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _cases.ExistsAsync(
            c => c.CaseNumber == request.CaseNumber, ct))
        {
            return Result<ExceptionCaseResponse>.Failure(Errors.Conflict(
                $"A case with number '{request.CaseNumber}' already exists."));
        }

        var created = Domain.ExceptionCase.Create(request.CaseNumber, request.SourceType,
            request.SourceId, request.Title, request.AssignedTo);
        if (created.IsFailure)
        {
            return Result<ExceptionCaseResponse>.Failure(created.Error!);
        }

        var exceptionCase = created.Value!;
        _cases.Add(exceptionCase);

        await _outbox.AddAsync("ExceptionCase", exceptionCase.Id,
            nameof(ExceptionCaseOpened),
            new ExceptionCaseOpened(_tenant.TenantId, exceptionCase.Id,
                exceptionCase.CaseNumber, exceptionCase.SourceType,
                exceptionCase.SourceId, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<ExceptionCaseResponse>.Failure(Errors.Conflict(
                $"A case with number '{request.CaseNumber}' already exists."));
        }

        return Result<ExceptionCaseResponse>.Success(
            ExceptionCaseResponse.From(exceptionCase));
    }
}
