using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.GlAccounts;

/// <summary>
/// Deactivates an ACTIVE GL account. An INACTIVE account cannot be used on
/// new journal lines (the AddJournalLine handler checks it), but existing
/// postings under it are untouched — deactivation never rewrites history.
/// </summary>
public sealed record DeactivateGlAccountCommand(Guid GlAccountId) : ICommand<GlAccountResponse>;

public sealed class DeactivateGlAccountCommandValidator
    : AbstractValidator<DeactivateGlAccountCommand>
{
    public DeactivateGlAccountCommandValidator()
    {
        RuleFor(x => x.GlAccountId).NotEmpty();
    }
}

public sealed class DeactivateGlAccountCommandHandler
    : IRequestHandler<DeactivateGlAccountCommand, Result<GlAccountResponse>>
{
    private readonly IGlAccountRepository _accounts;
    private readonly IUnitOfWork _uow;

    public DeactivateGlAccountCommandHandler(IGlAccountRepository accounts, IUnitOfWork uow)
    {
        _accounts = accounts;
        _uow = uow;
    }

    public async Task<Result<GlAccountResponse>> Handle(DeactivateGlAccountCommand cmd,
        CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(cmd.GlAccountId, ct);
        if (account is null)
        {
            return Result<GlAccountResponse>.Failure(Errors.NotFound("GlAccount"));
        }

        var deactivated = account.Deactivate();
        if (deactivated.IsFailure)
        {
            return Result<GlAccountResponse>.Failure(deactivated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<GlAccountResponse>.Success(GlAccountResponse.From(account));
    }
}
