using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Returns;

/// <summary>
/// Adds a line to a RECEIVED return — a correction before inspection starts.
/// Once the return is UNDER_INSPECTION its lines are fixed (quantities are
/// then recorded through <c>UpdateReturnLineCommand</c>, never by adding or
/// removing lines). No outbox event: the receipt event was already emitted
/// at creation, and the final restock/dispose events carry the full line list.
/// </summary>
public sealed record AddReturnLineCommand(Guid ReturnId, AddReturnLineRequest Request)
    : ICommand<ReturnLineResponse>;

public sealed class AddReturnLineCommandValidator : AbstractValidator<AddReturnLineCommand>
{
    public AddReturnLineCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.QtyReturned).GreaterThan(0);
        RuleFor(x => x.Request.Condition).Must(c => c is Domain.ReturnLine.Good
                or Domain.ReturnLine.Damaged or Domain.ReturnLine.Expired)
            .WithMessage("Condition must be GOOD, DAMAGED or EXPIRED.");
        RuleFor(x => x.Request.ReturnedValue).GreaterThanOrEqualTo(0);
    }
}

public sealed class AddReturnLineCommandHandler
    : IRequestHandler<AddReturnLineCommand, Result<ReturnLineResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IReturnLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public AddReturnLineCommandHandler(IReturnRepository returns, IReturnLineRepository lines,
        IUnitOfWork uow)
    {
        _returns = returns;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result<ReturnLineResponse>> Handle(AddReturnLineCommand cmd,
        CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(cmd.ReturnId, ct);
        if (ret is null)
        {
            return Result<ReturnLineResponse>.Failure(Errors.NotFound("Return"));
        }

        if (ret.Status != Domain.Return.Received)
        {
            return Result<ReturnLineResponse>.Failure(Errors.Validation(
                $"Lines can only be added to a RECEIVED return (current status: {ret.Status})."));
        }

        var created = Domain.ReturnLine.Create(cmd.ReturnId, cmd.Request.SkuId,
            cmd.Request.QtyReturned, cmd.Request.Condition, cmd.Request.ReturnedValue,
            cmd.Request.TaxAmount, cmd.Request.CgstAmount, cmd.Request.SgstAmount,
            cmd.Request.IgstAmount, cmd.Request.CessAmount);
        if (created.IsFailure)
        {
            return Result<ReturnLineResponse>.Failure(created.Error!);
        }

        var line = created.Value!;
        _lines.Add(line);
        await _uow.SaveChangesAsync(ct);
        return Result<ReturnLineResponse>.Success(ReturnLineResponse.From(line));
    }
}
