using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.Customers;
using Anaya.Customer.Application.Commands.CustomerAddresses;
using Anaya.Customer.Application.Commands.LoyaltyAccounts;
using Anaya.Customer.Application.Commands.LoyaltyTiers;
using Anaya.Customer.Application.Services;
using Anaya.Customer.Domain;
using Anaya.Customer.Infrastructure;
using Anaya.Customer.Infrastructure.Repositories;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Anaya.Customer.Tests;

/// <summary>
/// Database-gated tests (skipped unless CUSTOMER_TEST_CONNECTION is set).
/// These prove what the in-memory handler tests cannot: the real EF
/// repositories round-trip through PostgreSQL, the DDL unique constraints
/// (customer code, one loyalty account per customer) and foreign keys are
/// enforced by the database, the tenant query filter hides other tenants'
/// rows, and the real <c>EfInboxStore</c> records an event id exactly once —
/// the second recording returns false.
///
/// The schema is sql/11_customer.sql (schema "customer", incl. Slice 10 tables), run by
/// Babi — never by EF migrations. These tests assume it is already applied
/// to the database CUSTOMER_TEST_CONNECTION points at.
/// </summary>
public sealed class CustomerDbTests : IClassFixture<TestFixture>
{
    private readonly TestFixture _fixture;

    public CustomerDbTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    [RequiresPostgres]
    public async Task Customer_RoundTrips_ThroughRealRepositories_TenantStamped()
    {
        var code = "CUST-" + Guid.NewGuid().ToString("N")[..8];
        Guid customerId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var handler = new CreateCustomerCommandHandler(
                new CustomerRepository(db), db,
                new OutboxWriter(db, tenant), tenant, new CustomerIdentityOptions());

            var result = await handler.Handle(
                new CreateCustomerCommand(new CreateCustomerRequest(
                    code, "Meera Joshi", "9876543210", "meera@example.com", null)),
                CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            customerId = result.Value!.Id;
        }

        // A fresh context re-reads from the database: the row exists, the
        // tenant was stamped by SaveChangesAsync, and the outbox row is
        // PENDING with the real aggregate id.
        using (var db = _fixture.CreateDbContext())
        {
            var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId);
            customer.Should().NotBeNull();
            customer!.TenantId.Should().Be(_fixture.TenantId);
            customer.Code.Should().Be(code);
            customer.Status.Should().Be(Domain.Customer.Active);
            customer.IdentityKeyType.Should().Be(Domain.Customer.IdentityKeyPhone);
            customer.Version.Should().Be(1);

            var outbox = await db.OutboxEvents
                .Where(e => e.AggregateId == customerId)
                .ToListAsync();
            outbox.Should().ContainSingle();
            outbox[0].EventType.Should().Be(nameof(Anaya.Shared.Contracts.CustomerCreated));
            outbox[0].Status.Should().Be("PENDING");
            outbox[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }

    [RequiresPostgres]
    public async Task Customer_FullFlow_RoundTrips_CreateEnrollEarnRedeemTier_Deactivate()
    {
        var code = "CUST-" + Guid.NewGuid().ToString("N")[..8];
        Guid customerId;
        Guid accountId;
        Guid tierId;

        using (var db = _fixture.CreateDbContext())
        {
            var tenant = new FixedTenantProvider(_fixture.TenantId);
            var outbox = new OutboxWriter(db, tenant);
            var customers = new CustomerRepository(db);
            var accounts = new LoyaltyAccountRepository(db);
            var transactions = new LoyaltyTransactionRepository(db);
            var tiers = new LoyaltyTierRepository(db);
            var addresses = new CustomerAddressRepository(db);

            var created = await new CreateCustomerCommandHandler(customers, db, outbox, tenant, new CustomerIdentityOptions())
                .Handle(new CreateCustomerCommand(new CreateCustomerRequest(
                    code, "Meera Joshi", "9876543210", "meera@example.com", null)),
                    CancellationToken.None);
            created.IsSuccess.Should().BeTrue();
            customerId = created.Value!.Id;
            created.Value.Status.Should().Be(Domain.Customer.Active);

            var address = await new CreateCustomerAddressCommandHandler(customers, addresses, db)
                .Handle(new CreateCustomerAddressCommand(new CreateCustomerAddressRequest(
                    customerId, CustomerAddress.Home, "{\"city\":\"Mumbai\"}", true)),
                    CancellationToken.None);
            address.IsSuccess.Should().BeTrue();
            address.Value!.IsDefault.Should().BeTrue();

            var tier = await new CreateLoyaltyTierCommandHandler(tiers, db)
                .Handle(new CreateLoyaltyTierCommand(new CreateLoyaltyTierRequest(
                    "SILVER-" + code[5..], 100, 1.5m)),
                    CancellationToken.None);
            tier.IsSuccess.Should().BeTrue();
            tierId = tier.Value!.Id;

            var enrolled = await new EnrollLoyaltyAccountCommandHandler(
                    customers, accounts, db, outbox, tenant)
                .Handle(new EnrollLoyaltyAccountCommand(customerId), CancellationToken.None);
            enrolled.IsSuccess.Should().BeTrue();
            accountId = enrolled.Value!.Id;
            enrolled.Value.PointsBalance.Should().Be(0);

            var posting = new LoyaltyPostingService(customers, accounts, transactions,
                new LoyaltyPointsLotRepository(db), tiers,
                new CustomerAuditLogRepository(db), outbox, tenant, new LoyaltyOptions());
            var earned = await new EarnPointsCommandHandler(
                    accounts, customers, posting, db)
                .Handle(new EarnPointsCommand(accountId,
                    new EarnPointsRequest(120, null)),
                    CancellationToken.None);
            earned.IsSuccess.Should().BeTrue();
            earned.Value!.PointsBalance.Should().Be(120);
            earned.Value.Tier.Should().Be("SILVER-" + code[5..]);

            var redeemed = await new RedeemPointsCommandHandler(
                    accounts, customers, posting, db)
                .Handle(new RedeemPointsCommand(accountId,
                    new RedeemPointsRequest(40, null)),
                    CancellationToken.None);
            redeemed.IsSuccess.Should().BeTrue();
            redeemed.Value!.PointsBalance.Should().Be(80);
            redeemed.Value.Tier.Should().BeNull();

            var deactivated = await new DeactivateCustomerCommandHandler(customers, db)
                .Handle(new DeactivateCustomerCommand(customerId), CancellationToken.None);
            deactivated.IsSuccess.Should().BeTrue();
            deactivated.Value!.Status.Should().Be(Domain.Customer.Inactive);
        }

        // A fresh context re-reads the final states from the database.
        using (var db = _fixture.CreateDbContext())
        {
            var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId);
            customer.Should().NotBeNull();
            customer!.Status.Should().Be(Domain.Customer.Inactive);
            customer.TenantId.Should().Be(_fixture.TenantId);

            var account = await db.LoyaltyAccounts.FirstOrDefaultAsync(a => a.Id == accountId);
            account.Should().NotBeNull();
            account!.PointsBalance.Should().Be(80);
            account.Tier.Should().BeNull();

            var txns = await db.LoyaltyTransactions
                .Where(t => t.LoyaltyAccountId == accountId)
                .OrderBy(t => t.CreatedAt)
                .ToListAsync();
            txns.Should().HaveCount(2);
            txns[0].TxnType.Should().Be(LoyaltyTransaction.Earn);
            txns[0].PointsDelta.Should().Be(120);
            txns[1].TxnType.Should().Be(LoyaltyTransaction.Redeem);
            txns[1].PointsDelta.Should().Be(-40);

            var tier = await db.LoyaltyTiers.FirstOrDefaultAsync(t => t.Id == tierId);
            tier.Should().NotBeNull();
            tier!.MinPoints.Should().Be(100);

            var address = await db.CustomerAddresses
                .FirstOrDefaultAsync(a => a.CustomerId == customerId);
            address.Should().NotBeNull();
            address!.IsDefault.Should().BeTrue();

            var outboxRows = await db.OutboxEvents
                .Where(e => e.TenantId == _fixture.TenantId)
                .ToListAsync();
            outboxRows.Should().Contain(e => e.EventType == "CustomerCreated");
            outboxRows.Should().Contain(e => e.EventType == "LoyaltyAccountCreated");
            outboxRows.Should().Contain(e => e.EventType == "LoyaltyPointsEarned");
            outboxRows.Should().Contain(e => e.EventType == "LoyaltyPointsRedeemed");
            outboxRows.Should().Contain(e => e.EventType == "LoyaltyTierChanged");
            outboxRows.Should().OnlyContain(e => e.Status == "PENDING");
        }
    }

    [RequiresPostgres]
    public async Task UniqueConstraints_Enforced_CustomerCode_OneAccountPerCustomer()
    {
        var code = "CUST-" + Guid.NewGuid().ToString("N")[..8];

        using (var db = _fixture.CreateDbContext())
        {
            db.Customers.Add(Domain.Customer.Create(code, "Meera Joshi", "9876543210", null, null).Value!);
            await db.SaveChangesAsync();
        }

        // Same code, second customer.
        using (var db = _fixture.CreateDbContext())
        {
            db.Customers.Add(Domain.Customer.Create(code, "Arjun Rao", "9876543211", null, null).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // A second loyalty account for the same customer.
        using (var db = _fixture.CreateDbContext())
        {
            var customer = await db.Customers.FirstOrDefaultAsync(c => c.Code == code);
            customer.Should().NotBeNull();
            db.LoyaltyAccounts.Add(LoyaltyAccount.Create(customer!.Id).Value!);
            await db.SaveChangesAsync();

            db.LoyaltyAccounts.Add(LoyaltyAccount.Create(customer.Id).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task ForeignKeys_Enforced_AccountAddressTransactionNeedParent()
    {
        var customerId = Guid.NewGuid();
        var accountId = Guid.NewGuid();

        // A loyalty account pointing at a customer that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.LoyaltyAccounts.Add(LoyaltyAccount.Create(customerId).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // An address pointing at a customer that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.CustomerAddresses.Add(CustomerAddress.Create(customerId, CustomerAddress.Home,
                "{\"city\":\"Mumbai\"}", false).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // A transaction pointing at a loyalty account that does not exist.
        using (var db = _fixture.CreateDbContext())
        {
            db.LoyaltyTransactions.Add(LoyaltyTransaction.Create(
                accountId, null, 10, LoyaltyTransaction.Earn).Value!);
            Func<Task> act = async () => await db.SaveChangesAsync();
            await act.Should().ThrowAsync<DbUpdateException>();
        }
    }

    [RequiresPostgres]
    public async Task TenantFilter_HidesOtherTenantsRows()
    {
        var code = "CUST-" + Guid.NewGuid().ToString("N")[..8];
        var otherTenantId = Guid.NewGuid();

        using (var db = _fixture.CreateDbContext())
        {
            var customer = Domain.Customer.Create(code, "Meera Joshi", "9876543210", null, null).Value!;
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
            db.LoyaltyAccounts.Add(LoyaltyAccount.Create(customer.Id).Value!);
            await db.SaveChangesAsync();
        }

        // This tenant's context sees both rows.
        using (var db = _fixture.CreateDbContext())
        {
            var customers = await db.Customers.ToListAsync();
            customers.Should().Contain(c => c.Code == code);
            var accounts = await db.LoyaltyAccounts.ToListAsync();
            accounts.Should().ContainSingle();
        }

        // Another tenant's context must not see this tenant's rows.
        using (var otherDb = _fixture.CreateDbContext(otherTenantId))
        {
            var customers = await otherDb.Customers.ToListAsync();
            customers.Should().BeEmpty();
            var accounts = await otherDb.LoyaltyAccounts.ToListAsync();
            accounts.Should().BeEmpty();
        }
    }

    [RequiresPostgres]
    public async Task EfInboxStore_RecordsExactlyOnce()
    {
        using (var db = _fixture.CreateDbContext())
        {
            var inbox = new EfInboxStore(db);
            var eventId = "CustomerCreated:" + Guid.NewGuid().ToString("N");

            var first = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            first.Should().BeTrue();

            var second = await inbox.TryRecordAsync(eventId, _fixture.TenantId);
            second.Should().BeFalse();

            await db.SaveChangesAsync();

            var rows = await db.InboxEvents
                .IgnoreQueryFilters()
                .Where(e => e.EventId == eventId)
                .ToListAsync();
            rows.Should().ContainSingle();
            rows[0].Status.Should().Be("PROCESSED");
            rows[0].TenantId.Should().Be(_fixture.TenantId);
        }
    }
}
