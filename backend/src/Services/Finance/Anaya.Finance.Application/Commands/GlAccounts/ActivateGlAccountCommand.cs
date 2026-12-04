using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.GlAccounts;

/// <summary>Reactivates an INACTIVE GL account.</summary>
public sealed record ActivateGlAccountCommand(Guid GlAccountId) : ICommand<GlAccountResponse>;

public sealed class ActivateGlAccountCommandValidator
    : AbstractValidator<ActivateGlAccountCommand>
{
    public ActivateGlAccountCommandValidator()
    {
        RuleFor(x => x.GlAccountId).NotEmpty();
    }
}

public sealed class ActivateGlAccountCommandHandler
    : IRequestHandler<ActivateGlAccountCommand, Result<GlAccountResponse>>
{
    private readonly IGlAccountRepository _accounts;
    private readonly IUnitOfWork _uow;

    public ActivateGlAccountCommandHandler(IGlAccountRepository accounts, IUnitOfWork uow)
    {
        _accounts = accounts;
        _uow = uow;
    }

    public async Task<Result<GlAccountResponse>> Handle(ActivateGlAccountCommand cmd,
        CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(cmd.GlAccountId, ct);
        if (account is null)
        {
            return Result<GlAccountResponse>.Failure(Errors.NotFound("GlAccount"));
        }

        var activated = account.Activate();
        if (activated.IsFailure)
        {
            return Result<GlAccountResponse>.Failure(activated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<GlAccountResponse>.Success(GlAccountResponse.From(account));
    }
}
