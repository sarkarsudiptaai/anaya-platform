using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Application.Services;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application.Commands.LoyaltyAccounts;

/// <summary>Signed manual adjustment (correction/goodwill), permission-gated to customer.loyalty.adjust at the API. Never below zero; manual adjustments do not create debt.</summary>
public sealed record AdjustPointsCommand(Guid LoyaltyAccountId, AdjustPointsRequest Request)
    : ICommand<LoyaltyAccountResponse>;

public sealed class AdjustPointsCommandValidator : AbstractValidator<AdjustPointsCommand>
{
    public AdjustPointsCommandValidator()
    {
        RuleFor(x => x.LoyaltyAccountId).NotEmpty();
        RuleFor(x => x.Request.PointsDelta).NotEqual(0);
        RuleFor(x => x.Request.SaleId).Must(id => id != Guid.Empty)
            .When(x => x.Request.SaleId.HasValue);
        RuleFor(x => x.Request.IdempotencyKey).MaximumLength(128)
            .When(x => x.Request.IdempotencyKey is not null);
    }
}

public sealed class AdjustPointsCommandHandler
    : IRequestHandler<AdjustPointsCommand, Result<LoyaltyAccountResponse>>
{
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ICustomerRepository _customers;
    private readonly LoyaltyPostingService _posting;
    private readonly IUnitOfWork _uow;

    public AdjustPointsCommandHandler(ILoyaltyAccountRepository accounts,
        ICustomerRepository customers, LoyaltyPostingService posting, IUnitOfWork uow)
    {
        _accounts = accounts;
        _customers = customers;
        _posting = posting;
        _uow = uow;
    }

    public async Task<Result<LoyaltyAccountResponse>> Handle(AdjustPointsCommand cmd,
        CancellationToken ct)
    {
        var account = await _accounts.GetByIdAsync(cmd.LoyaltyAccountId, ct);
        if (account is null)
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.NotFound("LoyaltyAccount"));
        }

        var customer = await _customers.GetByIdAsync(account.CustomerId, ct);
        if (customer is null)
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.NotFound("Customer"));
        }

        if (customer.Status != Domain.Customer.Active)
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.Validation(
                "Points cannot change for a customer who is not ACTIVE."));
        }

        var posted = await _posting.AdjustAsync(customer, account, cmd.Request.PointsDelta, cmd.Request.SaleId,
            cmd.Request.IdempotencyKey, cmd.Request.Reason, ct);
        if (posted.IsFailure)
        {
            return Result<LoyaltyAccountResponse>.Failure(posted.Error!);
        }

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Version concurrency token: a concurrent posting won. The
            // caller retries against the fresh balance — never double-spend.
            return Result<LoyaltyAccountResponse>.Failure(Errors.Conflict(
                "Loyalty account changed concurrently; retry against the fresh balance."));
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.Conflict(
                "IdempotencyKey was already used."));
        }

        return Result<LoyaltyAccountResponse>.Success(LoyaltyAccountResponse.From(account));
    }
}
