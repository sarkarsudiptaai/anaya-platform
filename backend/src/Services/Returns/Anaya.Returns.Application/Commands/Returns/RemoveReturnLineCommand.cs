using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Returns;

/// <summary>
/// Removes a line from a RECEIVED return — a correction before inspection
/// starts. The return keeps at least one line: removing the last line is
/// rejected (a return with no goods is not a return). No outbox event.
/// </summary>
public sealed record RemoveReturnLineCommand(Guid ReturnId, Guid ReturnLineId) : ICommand;

public sealed class RemoveReturnLineCommandValidator
    : AbstractValidator<RemoveReturnLineCommand>
{
    public RemoveReturnLineCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.ReturnLineId).NotEmpty();
    }
}

public sealed class RemoveReturnLineCommandHandler
    : IRequestHandler<RemoveReturnLineCommand, Result>
{
    private readonly IReturnRepository _returns;
    private readonly IReturnLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public RemoveReturnLineCommandHandler(IReturnRepository returns,
        IReturnLineRepository lines, IUnitOfWork uow)
    {
        _returns = returns;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result> Handle(RemoveReturnLineCommand cmd, CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(cmd.ReturnId, ct);
        if (ret is null)
        {
            return Result.Failure(Errors.NotFound("Return"));
        }

        if (ret.Status != Domain.Return.Received)
        {
            return Result.Failure(Errors.Validation(
                $"Lines can only be removed from a RECEIVED return (current status: {ret.Status})."));
        }

        var line = await _lines.GetByIdAsync(cmd.ReturnLineId, ct);
        if (line is null || line.ReturnId != cmd.ReturnId)
        {
            return Result.Failure(Errors.NotFound("ReturnLine"));
        }

        var all = await ReturnHelpers.ListAllLinesAsync(_lines, cmd.ReturnId, ct);
        if (all.Count <= 1)
        {
            return Result.Failure(Errors.Validation(
                "The last line of a return cannot be removed."));
        }

        _lines.Remove(line);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
