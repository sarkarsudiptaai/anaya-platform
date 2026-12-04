using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Returns;

/// <summary>
/// Records the inspector's decision for one line: the assessed condition and
/// how much of the returned quantity is restocked or disposed. Only while the
/// return is UNDER_INSPECTION — before inspection the quantities are unknown,
/// after the outcome they are final. Restocked + disposed can never exceed
/// what was returned; the remainder stays in quarantine until it is accounted
/// for. No outbox event: the outcome events carry the final line quantities.
/// </summary>
public sealed record UpdateReturnLineCommand(Guid ReturnId, Guid ReturnLineId,
    UpdateReturnLineRequest Request) : ICommand<ReturnLineResponse>;

public sealed class UpdateReturnLineCommandValidator
    : AbstractValidator<UpdateReturnLineCommand>
{
    public UpdateReturnLineCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.ReturnLineId).NotEmpty();
        RuleFor(x => x.Request.Condition).Must(c => c is Domain.ReturnLine.Good
                or Domain.ReturnLine.Damaged or Domain.ReturnLine.Expired)
            .WithMessage("Condition must be GOOD, DAMAGED or EXPIRED.");
        RuleFor(x => x.Request.QtyRestocked).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.QtyDisposed).GreaterThanOrEqualTo(0);
    }
}

public sealed class UpdateReturnLineCommandHandler
    : IRequestHandler<UpdateReturnLineCommand, Result<ReturnLineResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IReturnLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public UpdateReturnLineCommandHandler(IReturnRepository returns,
        IReturnLineRepository lines, IUnitOfWork uow)
    {
        _returns = returns;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<ReturnLineResponse>> Handle(UpdateReturnLineCommand cmd,
        CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(cmd.ReturnId, ct);
        if (ret is null)
        {
            return Result<ReturnLineResponse>.Failure(Errors.NotFound("Return"));
        }

        if (ret.Status != Domain.Return.UnderInspection)
        {
            return Result<ReturnLineResponse>.Failure(Errors.Validation(
                $"Lines can only be inspected while the return is UNDER_INSPECTION " +
                $"(current status: {ret.Status})."));
        }

        var line = await _lines.GetByIdAsync(cmd.ReturnLineId, ct);
        if (line is null || line.ReturnId != cmd.ReturnId)
        {
            return Result<ReturnLineResponse>.Failure(Errors.NotFound("ReturnLine"));
        }

        var updated = line.UpdateInspection(cmd.Request.Condition, cmd.Request.QtyRestocked,
            cmd.Request.QtyDisposed);
        if (updated.IsFailure)
        {
            return Result<ReturnLineResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ReturnLineResponse>.Success(ReturnLineResponse.From(line));
    }
}
