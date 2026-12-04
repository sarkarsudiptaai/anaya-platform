using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application.Commands.LoyaltyAccounts;

/// <summary>
/// Enrols a customer in the loyalty programme: creates the one loyalty
/// account for the customer (customer_id is UNIQUE in the DDL), starting at
/// zero points with no tier. The customer must exist and be ACTIVE. A
/// second enrolment for the same customer returns 409. Enrolment is an
/// explicit call — creating a customer does not create an account, so a
/// customer can exist without being in the programme. Emits
/// <c>LoyaltyAccountCreated</c>.
/// </summary>
public sealed record EnrollLoyaltyAccountCommand(Guid CustomerId)
    : ICommand<LoyaltyAccountResponse>;

public sealed class EnrollLoyaltyAccountCommandValidator
    : AbstractValidator<EnrollLoyaltyAccountCommand>
{
    public EnrollLoyaltyAccountCommandValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
    }
}

public sealed class EnrollLoyaltyAccountCommandHandler
    : IRequestHandler<EnrollLoyaltyAccountCommand, Result<LoyaltyAccountResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public EnrollLoyaltyAccountCommandHandler(ICustomerRepository customers,
        ILoyaltyAccountRepository accounts, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _customers = customers;
        _accounts = accounts;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<LoyaltyAccountResponse>> Handle(EnrollLoyaltyAccountCommand cmd,
        CancellationToken ct)
    {
        var customer = await _customers.GetByIdAsync(cmd.CustomerId, ct);
        if (customer is null)
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.NotFound("Customer"));
        }

        if (customer.Status != Domain.Customer.Active)
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.Validation(
                "Only an ACTIVE customer can be enrolled in the loyalty programme."));
        }

        if (await _accounts.ExistsAsync(a => a.CustomerId == cmd.CustomerId, ct))
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.Conflict(
                "Customer already has a loyalty account."));
        }

        var created = Domain.LoyaltyAccount.Create(cmd.CustomerId);
        if (created.IsFailure)
        {
            return Result<LoyaltyAccountResponse>.Failure(created.Error!);
        }

        var account = created.Value!;
        _accounts.Add(account);

        await _outbox.AddAsync("LoyaltyAccount", account.Id, nameof(LoyaltyAccountCreated),
            new LoyaltyAccountCreated(_tenant.TenantId, account.CustomerId, account.Id,
                DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<LoyaltyAccountResponse>.Failure(Errors.Conflict(
                "Customer already has a loyalty account."));
        }

        return Result<LoyaltyAccountResponse>.Success(LoyaltyAccountResponse.From(account));
    }
}
