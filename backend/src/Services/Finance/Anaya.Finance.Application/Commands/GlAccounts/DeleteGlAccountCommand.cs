using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.GlAccounts;

/// <summary>
/// Deletes a GL account. Guarded 409 when the account has child accounts
/// (parent_id references) or journal lines referencing it — the DDL FKs
/// would reject the delete, and the guard turns that into a clean 409
/// instead of a 500.
/// </summary>
public sealed record DeleteGlAccountCommand(Guid GlAccountId) : ICommand;

public sealed class DeleteGlAccountCommandValidator : AbstractValidator<DeleteGlAccountCommand>
{
    public DeleteGlAccountCommandValidator()
    {
        RuleFor(x => x.GlAccountId).NotEmpty();
    }
}

public sealed class DeleteGlAccountCommandHandler
    : IRequestHandler<DeleteGlAccountCommand, Result>
{
    private readonly IGlAccountRepository _accounts;
    private readonly IJournalLineRepository _lines;
    private readonly IUnitOfWork _uow;

    public DeleteGlAccountCommandHandler(IGlAccountRepository accounts,
        IJournalLineRepository lines, IUnitOfWork uow)
    {
        _accounts = accounts;
        _lines = lines;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteGlAccountCommand cmd, CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(cmd.GlAccountId, ct);
        if (account is null)
        {
            return Result.Failure(Errors.NotFound("GlAccount"));
        }

        if (await _accounts.ExistsAsync(a => a.ParentId == cmd.GlAccountId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "GL account has child accounts and cannot be deleted."));
        }

        if (await _lines.ExistsAsync(l => l.GlAccountId == cmd.GlAccountId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "GL account has journal lines and cannot be deleted."));
        }

        _accounts.Remove(account);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
