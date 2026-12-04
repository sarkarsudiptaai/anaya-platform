using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Returns;

/// <summary>
/// Moves a RECEIVED return into inspection. The return must have at least one
/// line — a return with no goods cannot be inspected. No outbox event:
/// starting inspection is internal; the inspection decision is the event.
/// </summary>
public sealed record StartInspectionCommand(Guid ReturnId) : ICommand<ReturnResponse>;

public sealed class StartInspectionCommandValidator
    : AbstractValidator<StartInspectionCommand>
{
    public StartInspectionCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
    }
}

public sealed class StartInspectionCommandHandler
    : IRequestHandler<StartInspectionCommand, Result<ReturnResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IReturnLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public StartInspectionCommandHandler(IReturnRepository returns,
        IReturnLineRepository lines, IUnitOfWork uow)
    {
        _returns = returns;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<ReturnResponse>> Handle(StartInspectionCommand cmd,
        CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(cmd.ReturnId, ct);
        if (ret is null)
        {
            return Result<ReturnResponse>.Failure(Errors.NotFound("Return"));
        }

        var lines = await ReturnHelpers.ListAllLinesAsync(_lines, cmd.ReturnId, ct);
        if (lines.Count == 0)
        {
            return Result<ReturnResponse>.Failure(Errors.Validation(
                "A return with no lines cannot move to inspection."));
        }

        var started = ret.StartInspection();
        if (started.IsFailure)
        {
            return Result<ReturnResponse>.Failure(started.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ReturnResponse>.Success(ReturnResponse.From(ret));
    }
}
