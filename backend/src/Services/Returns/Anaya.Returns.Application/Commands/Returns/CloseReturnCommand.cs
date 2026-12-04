using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Commands.Returns;

/// <summary>
/// Closes a return that has reached one of its four outcomes (RESTOCKED,
/// EXCHANGED, REFUNDED or DISPOSED). No outbox event: closing is bookkeeping,
/// like Orders' close.
/// </summary>
public sealed record CloseReturnCommand(Guid ReturnId) : ICommand<ReturnResponse>;

public sealed class CloseReturnCommandValidator : AbstractValidator<CloseReturnCommand>
{
    public CloseReturnCommandValidator()
    {
        RuleFor(x => x.ReturnId).NotEmpty();
    }
}

public sealed class CloseReturnCommandHandler
    : IRequestHandler<CloseReturnCommand, Result<ReturnResponse>>
{
    private readonly IReturnRepository _returns;
    private readonly IUnitOfWork _uow;

    public CloseReturnCommandHandler(IReturnRepository returns, IUnitOfWork uow)
    {
        _returns = returns;
        _uow = uow;
    }

    public async Task<Result<ReturnResponse>> Handle(CloseReturnCommand cmd,
        CancellationToken ct)
    {
        var ret = await _returns.GetByIdAsync(cmd.ReturnId, ct);
        if (ret is null)
        {
            return Result<ReturnResponse>.Failure(Errors.NotFound("Return"));
        }

        var closed = ret.Close();
        if (closed.IsFailure)
        {
            return Result<ReturnResponse>.Failure(closed.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ReturnResponse>.Success(ReturnResponse.From(ret));
    }
}
