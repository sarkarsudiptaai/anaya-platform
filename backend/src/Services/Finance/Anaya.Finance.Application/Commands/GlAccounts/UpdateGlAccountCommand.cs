using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Commands.GlAccounts;

/// <summary>
/// Renames a GL account. Only the name is editable — the account type is
/// set at creation and never changes, and there is no reparenting.
/// </summary>
public sealed record UpdateGlAccountCommand(Guid GlAccountId, UpdateGlAccountRequest Request)
    : ICommand<GlAccountResponse>;

public sealed class UpdateGlAccountCommandValidator : AbstractValidator<UpdateGlAccountCommand>
{
    public UpdateGlAccountCommandValidator()
    {
        RuleFor(x => x.GlAccountId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class UpdateGlAccountCommandHandler
    : IRequestHandler<UpdateGlAccountCommand, Result<GlAccountResponse>>
{
    private readonly IGlAccountRepository _accounts;
    private readonly IUnitOfWork _uow;

    public UpdateGlAccountCommandHandler(IGlAccountRepository accounts, IUnitOfWork uow)
    {
        _accounts = accounts;
        _uow = uow;
    }

    public async Task<Result<GlAccountResponse>> Handle(UpdateGlAccountCommand cmd,
        CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(cmd.GlAccountId, ct);
        if (account is null)
        {
            return Result<GlAccountResponse>.Failure(Errors.NotFound("GlAccount"));
        }

        var updated = account.Update(cmd.Request.Name);
        if (updated.IsFailure)
        {
            return Result<GlAccountResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<GlAccountResponse>.Success(GlAccountResponse.From(account));
    }
}
