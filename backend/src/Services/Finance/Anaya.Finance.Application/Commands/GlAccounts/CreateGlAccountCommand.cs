using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Finance.Application.Commands.GlAccounts;

/// <summary>
/// Creates an ACTIVE GL account. Code is unique per tenant — a duplicate
/// returns 409. The parent, when given, must exist (404). Emits
/// <c>GlAccountCreated</c>.
/// </summary>
public sealed record CreateGlAccountCommand(CreateGlAccountRequest Request)
    : ICommand<GlAccountResponse>;

public sealed class CreateGlAccountCommandValidator : AbstractValidator<CreateGlAccountCommand>
{
    public CreateGlAccountCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.AccountType).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.ParentId).NotEmpty().When(x => x.Request.ParentId.HasValue);
    }
}

public sealed class CreateGlAccountCommandHandler
    : IRequestHandler<CreateGlAccountCommand, Result<GlAccountResponse>>
{
    private readonly IGlAccountRepository _accounts;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateGlAccountCommandHandler(IGlAccountRepository accounts, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _accounts = accounts;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<GlAccountResponse>> Handle(CreateGlAccountCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (request.ParentId.HasValue
            && await _accounts.GetByIdAsync(request.ParentId.Value, ct) is null)
        {
            return Result<GlAccountResponse>.Failure(Errors.NotFound("GlAccount"));
        }

        if (await _accounts.ExistsAsync(a => a.Code == request.Code, ct))
        {
            return Result<GlAccountResponse>.Failure(Errors.Conflict(
                $"GL account {request.Code} already exists."));
        }

        var created = Domain.GlAccount.Create(request.Code, request.Name,
            request.AccountType, request.ParentId);
        if (created.IsFailure)
        {
            return Result<GlAccountResponse>.Failure(created.Error!);
        }

        var account = created.Value!;
        _accounts.Add(account);

        await _outbox.AddAsync("GlAccount", account.Id, nameof(GlAccountCreated),
            new GlAccountCreated(_tenant.TenantId, account.Id, account.Code,
                account.Name, account.AccountType, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<GlAccountResponse>.Failure(Errors.Conflict(
                $"GL account {request.Code} already exists."));
        }

        return Result<GlAccountResponse>.Success(GlAccountResponse.From(account));
    }
}
