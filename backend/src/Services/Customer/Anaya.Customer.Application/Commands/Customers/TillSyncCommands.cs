using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Application.Services;
using Anaya.Customer.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using MediatR;

namespace Anaya.Customer.Application.Commands.Customers;

/// <summary>
/// Slice 10 Part B device-pack bootstrap/repair: republish a till
/// snapshot for every customer (live rows as upserts, merged as
/// survivor-pointer tombstones, erased as delete tombstones) so POS
/// packs converge even for customers created before the producer
/// existed or after a missed event. Manager action
/// (customer.campaign.manage is NOT reused — controller gates on
/// customer.write); idempotent in effect (same snapshot re-applied).
/// </summary>
public sealed record RepublishTillSyncCommand
    : ICommand<TillSyncRepublishResponse>;

public sealed class RepublishTillSyncCommandHandler
    : IRequestHandler<RepublishTillSyncCommand, Result<TillSyncRepublishResponse>>
{
    private readonly ICustomerRepository _customers;
    private readonly ILoyaltyAccountRepository _accounts;
    private readonly ICustomerCreditAccountRepository _creditAccounts;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public RepublishTillSyncCommandHandler(ICustomerRepository customers,
        ILoyaltyAccountRepository accounts,
        ICustomerCreditAccountRepository creditAccounts, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _customers = customers; _accounts = accounts;
        _creditAccounts = creditAccounts; _uow = uow; _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<TillSyncRepublishResponse>> Handle(
        RepublishTillSyncCommand cmd, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var published = 0;
        var tombstones = 0;
        foreach (var customer in await RepoPaging.ListAllAsync(_customers,
                     null, ct))
        {
            var account = await _accounts.GetByCustomerIdAsync(customer.Id, ct);
            var credit = await _creditAccounts.GetByCustomerIdAsync(
                customer.Id, ct);
            await _outbox.AddAsync("Customer", customer.Id,
                nameof(CustomerTillSnapshotChanged),
                TillSnapshot.For(_tenant.TenantId, customer, account, credit,
                    now), ct);
            if (customer.Status is Domain.Customer.Merged
                or Domain.Customer.Erased)
            {
                tombstones++;
            }
            else
            {
                published++;
            }
        }

        await _uow.SaveChangesAsync(ct);
        return Result<TillSyncRepublishResponse>.Success(
            new TillSyncRepublishResponse(published, tombstones, now));
    }
}
