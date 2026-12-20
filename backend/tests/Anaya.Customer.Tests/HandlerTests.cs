using System.Linq.Expressions;
using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.CustomerAddresses;
using Anaya.Customer.Application.Commands.Customers;
using Anaya.Customer.Application.Commands.LoyaltyAccounts;
using Anaya.Customer.Application.Commands.LoyaltyTiers;
using Anaya.Customer.Application.Queries.CustomerAddresses;
using Anaya.Customer.Application.Queries.Customers;
using Anaya.Customer.Application.Queries.LoyaltyAccounts;
using Anaya.Customer.Application.Queries.LoyaltyTiers;
using Anaya.Customer.Application.Repositories;
using Anaya.Customer.Application.Services;
using Anaya.Customer.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentAssertions;
using Xunit;

namespace Anaya.Customer.Tests;

/// <summary>
/// Handler tests for the Customer service, against hand-written in-memory fake
/// repositories — no Moq, no database. The ValidationBehavior pipeline is
/// NOT exercised here (see ValidatorTests); these tests prove handler logic:
/// the customer lifecycle (ACTIVE ↔ INACTIVE, guarded delete), the loyalty
/// rules (earn adds points + records an EARN transaction, redemption cannot
/// take the balance below zero, expiry is an ADJUST with a negative delta,
/// a transaction never changes after it is written), the tier recompute
/// (greatest min_points not exceeding the balance, LoyaltyTierChanged only
/// when the tier actually changes), the one-default-address rule, the
/// duplicate-code 409, and that every outbox write forwards the entity's
/// real id (the Catalog v1 Guid.Empty bug must not recur).
///
/// VERIFIED handler surface (read from Anaya.Customer.Application on
/// 2026-12-04 — commands wrap *Request records; handlers take aggregate
/// repository interfaces, never DbSets):
///   Commands (17): Create/Update/Delete/Activate/DeactivateCustomer,
///     Create/Update/Delete/SetDefaultCustomerAddress,
///     EnrollLoyaltyAccount, Earn/Redeem/Adjust/ExpirePoints,
///     Create/Update/DeleteLoyaltyTier.
///   Queries (9): Get/ListCustomer(s), Get/ListCustomerAddress(es),
///     GetLoyaltyAccountById, GetLoyaltyAccountByCustomer,
///     ListLoyaltyTransactions, Get/ListLoyaltyTier(s).
///   Consumers (Slice 10 Part A): PosSaleCompleted earn, PosSaleVoided
///     clawback/reversal, ReturnRefunded proportional clawback — covered
///     in Slice10Tests; the DB tests prove the inbox records exactly once.
///   Outbox events (6, Shared.Contracts): CustomerCreated (aggregate
///     "Customer"), LoyaltyAccountCreated, LoyaltyPointsEarned,
///     LoyaltyPointsRedeemed, LoyaltyPointsAdjusted, LoyaltyTierChanged
///     (all aggregate "LoyaltyAccount"). No event on customer update,
///     activate, deactivate or delete, on any address change, or on tier
///     create/update/delete — those are master-data bookkeeping, not
///     cross-service facts.
///   One in-memory-only caveat, documented where it bites: the fake unit
///     of work has no transaction, so a handler that mutates entities and
///     then fails leaves the mutations in memory. The points handlers
///     mutate the account before creating the transaction row, so a failed
///     transaction creation (impossible after the balance check, but a test
///     must not rely on it) would leave the balance moved. No test asserts
///     balance state after a failed points command — it asserts the
///     failure result and the absence of a transaction row instead.
///   A second in-memory difference, handled by the fakes (see
///     <see cref="InMemoryRepository{T}"/>): EF Core queries do not see
///     entities added but not yet saved. The fake therefore stages added
///     entities until SaveChangesAsync, exactly like EF.
/// </summary>
public sealed class HandlerTests
{
    // ------------------------------------------------------------------
    // CreateCustomer.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateCustomer_Succeeds_EmitsCustomerCreated_WithRealId_NoAccount()
    {
        var world = new World();

        var result = await world.CreateCustomerHandler().Handle(
            new CreateCustomerCommand(new CreateCustomerRequest(
                "CUST-1001", "Meera Joshi", "9876543210", "meera@example.com", null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("CUST-1001");
        result.Value.FullName.Should().Be("Meera Joshi");
        result.Value.Status.Should().Be(Domain.Customer.Active);
        result.Value.IdentityKeyType.Should().Be(Domain.Customer.IdentityKeyPhone);
        world.Customers.Items.Should().ContainSingle();
        world.Accounts.Items.Should().BeEmpty();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("Customer");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(CustomerCreated));
        var evt = (CustomerCreated)payload;
        evt.CustomerId.Should().Be(result.Value.Id);
        evt.Code.Should().Be("CUST-1001");
        evt.FullName.Should().Be("Meera Joshi");
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task CreateCustomer_DuplicateCode_ReturnsConflict()
    {
        var world = new World();
        world.SeedCustomer("CUST-1001");

        var duplicate = await world.CreateCustomerHandler().Handle(
            new CreateCustomerCommand(new CreateCustomerRequest(
                "CUST-1001", "Someone Else", "9876543211", null, null)),
            CancellationToken.None);

        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("conflict");
        world.Outbox.Written.Should().BeEmpty();
        world.Customers.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateCustomer_EmptyCode_ReturnsFailure()
    {
        var world = new World();

        var result = await world.CreateCustomerHandler().Handle(
            new CreateCustomerCommand(new CreateCustomerRequest(
                "", "Meera Joshi", "9876543210", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Customers.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // UpdateCustomer.
    // ------------------------------------------------------------------

    [Fact]
    public async Task UpdateCustomer_Succeeds_CodeUnchanged()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");

        var result = await world.UpdateCustomerHandler().Handle(
            new UpdateCustomerCommand(customer.Id, new UpdateCustomerRequest(
                "Meera J", "9999999999", "meera@example.com", null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Code.Should().Be("CUST-1001");
        result.Value.FullName.Should().Be("Meera J");
        result.Value.Phone.Should().Be("9999999999");
        result.Value.IdentityKeyType.Should().Be(Domain.Customer.IdentityKeyPhone);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateCustomer_UnknownCustomer_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateCustomerHandler().Handle(
            new UpdateCustomerCommand(Guid.NewGuid(), new UpdateCustomerRequest(
                "Meera J", "9876543210", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task UpdateCustomer_EmptyFullName_ReturnsFailure()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");

        var result = await world.UpdateCustomerHandler().Handle(
            new UpdateCustomerCommand(customer.Id, new UpdateCustomerRequest(
                "", "9876543210", null, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        customer.FullName.Should().Be("Meera Joshi");
    }

    // ------------------------------------------------------------------
    // DeleteCustomer.
    // ------------------------------------------------------------------

    [Fact]
    public async Task DeleteCustomer_Unused_Succeeds()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");

        var result = await world.DeleteCustomerHandler().Handle(
            new DeleteCustomerCommand(customer.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Customers.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteCustomer_WithLoyaltyAccount_ReturnsConflict()
    {
        var world = new World();
        var (customer, _) = world.SeedEnrolledCustomer("CUST-1001");

        var result = await world.DeleteCustomerHandler().Handle(
            new DeleteCustomerCommand(customer.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Customers.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteCustomer_WithAddress_ReturnsConflict()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        world.SeedAddress(customer.Id);

        var result = await world.DeleteCustomerHandler().Handle(
            new DeleteCustomerCommand(customer.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Customers.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task DeleteCustomer_UnknownCustomer_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteCustomerHandler().Handle(
            new DeleteCustomerCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Activate / Deactivate.
    // ------------------------------------------------------------------

    [Fact]
    public async Task ActivateCustomer_FromInactive_Succeeds_NoEvent()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        await world.DeactivateCustomerHandler().Handle(
            new DeactivateCustomerCommand(customer.Id), CancellationToken.None);

        var result = await world.ActivateCustomerHandler().Handle(
            new ActivateCustomerCommand(customer.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Domain.Customer.Active);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task ActivateCustomer_WhenActive_ReturnsValidation()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");

        var result = await world.ActivateCustomerHandler().Handle(
            new ActivateCustomerCommand(customer.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task ActivateCustomer_UnknownCustomer_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ActivateCustomerHandler().Handle(
            new ActivateCustomerCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeactivateCustomer_FromActive_Succeeds_NoEvent()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");

        var result = await world.DeactivateCustomerHandler().Handle(
            new DeactivateCustomerCommand(customer.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(Domain.Customer.Inactive);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task DeactivateCustomer_WhenInactive_ReturnsValidation()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        await world.DeactivateCustomerHandler().Handle(
            new DeactivateCustomerCommand(customer.Id), CancellationToken.None);

        var result = await world.DeactivateCustomerHandler().Handle(
            new DeactivateCustomerCommand(customer.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
    }

    [Fact]
    public async Task DeactivateCustomer_UnknownCustomer_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeactivateCustomerHandler().Handle(
            new DeactivateCustomerCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Customer addresses.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateCustomerAddress_Succeeds_NoEvent()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");

        var result = await world.CreateCustomerAddressHandler().Handle(
            new CreateCustomerAddressCommand(new CreateCustomerAddressRequest(
                customer.Id, CustomerAddress.Home, "{\"city\":\"Mumbai\"}", true)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CustomerId.Should().Be(customer.Id);
        result.Value.AddressType.Should().Be(CustomerAddress.Home);
        result.Value.IsDefault.Should().BeTrue();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateCustomerAddress_UnknownCustomer_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.CreateCustomerAddressHandler().Handle(
            new CreateCustomerAddressCommand(new CreateCustomerAddressRequest(
                Guid.NewGuid(), CustomerAddress.Home, "{}", false)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task CreateCustomerAddress_NewDefault_ClearsOtherDefaults()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        var first = world.SeedAddress(customer.Id, isDefault: true);

        var result = await world.CreateCustomerAddressHandler().Handle(
            new CreateCustomerAddressCommand(new CreateCustomerAddressRequest(
                customer.Id, CustomerAddress.Work, "{\"city\":\"Pune\"}", true)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.IsDefault.Should().BeTrue();
        first.IsDefault.Should().BeFalse();
        world.Addresses.Items.Count(a => a.IsDefault).Should().Be(1);
    }

    [Fact]
    public async Task CreateCustomerAddress_NonDefault_LeavesExistingDefault()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        var first = world.SeedAddress(customer.Id, isDefault: true);

        var result = await world.CreateCustomerAddressHandler().Handle(
            new CreateCustomerAddressCommand(new CreateCustomerAddressRequest(
                customer.Id, CustomerAddress.Work, "{\"city\":\"Pune\"}", false)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.IsDefault.Should().BeFalse();
        first.IsDefault.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateCustomerAddress_Succeeds()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        var address = world.SeedAddress(customer.Id);

        var result = await world.UpdateCustomerAddressHandler().Handle(
            new UpdateCustomerAddressCommand(address.Id,
                new UpdateCustomerAddressRequest(CustomerAddress.Work,
                    "{\"city\":\"Pune\"}", false)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.AddressType.Should().Be(CustomerAddress.Work);
        result.Value.Address.Should().Be("{\"city\":\"Pune\"}");
    }

    [Fact]
    public async Task UpdateCustomerAddress_UnknownAddress_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateCustomerAddressHandler().Handle(
            new UpdateCustomerAddressCommand(Guid.NewGuid(),
                new UpdateCustomerAddressRequest(CustomerAddress.Work, "{}", false)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task UpdateCustomerAddress_MakeDefault_ClearsOthers()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        var first = world.SeedAddress(customer.Id, isDefault: true);
        var second = world.SeedAddress(customer.Id,
            addressType: CustomerAddress.Work, isDefault: false);

        var result = await world.UpdateCustomerAddressHandler().Handle(
            new UpdateCustomerAddressCommand(second.Id,
                new UpdateCustomerAddressRequest(CustomerAddress.Work,
                    "{\"city\":\"Pune\"}", true)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.IsDefault.Should().BeTrue();
        first.IsDefault.Should().BeFalse();
        world.Addresses.Items.Count(a => a.IsDefault).Should().Be(1);
    }

    [Fact]
    public async Task DeleteCustomerAddress_Succeeds()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        var address = world.SeedAddress(customer.Id);

        var result = await world.DeleteCustomerAddressHandler().Handle(
            new DeleteCustomerAddressCommand(address.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Addresses.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteCustomerAddress_UnknownAddress_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteCustomerAddressHandler().Handle(
            new DeleteCustomerAddressCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task SetDefaultCustomerAddress_Succeeds_ClearsOthers()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        var first = world.SeedAddress(customer.Id, isDefault: true);
        var second = world.SeedAddress(customer.Id,
            addressType: CustomerAddress.Work, isDefault: false);

        var result = await world.SetDefaultCustomerAddressHandler().Handle(
            new SetDefaultCustomerAddressCommand(second.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.IsDefault.Should().BeTrue();
        first.IsDefault.Should().BeFalse();
        world.Addresses.Items.Count(a => a.IsDefault).Should().Be(1);
    }

    [Fact]
    public async Task SetDefaultCustomerAddress_UnknownAddress_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.SetDefaultCustomerAddressHandler().Handle(
            new SetDefaultCustomerAddressCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task SetDefaultCustomerAddress_AlreadyDefault_Succeeds()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        var address = world.SeedAddress(customer.Id, isDefault: true);

        var result = await world.SetDefaultCustomerAddressHandler().Handle(
            new SetDefaultCustomerAddressCommand(address.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.IsDefault.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // EnrollLoyaltyAccount.
    // ------------------------------------------------------------------

    [Fact]
    public async Task EnrollLoyaltyAccount_Succeeds_EmitsAccountCreated_ZeroBalance()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");

        var result = await world.EnrollLoyaltyAccountHandler().Handle(
            new EnrollLoyaltyAccountCommand(customer.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CustomerId.Should().Be(customer.Id);
        result.Value.PointsBalance.Should().Be(0);
        result.Value.Tier.Should().BeNull();
        world.Accounts.Items.Should().ContainSingle();
        world.Outbox.Written.Should().ContainSingle();
        var (aggregateType, aggregateId, eventType, payload) = world.Outbox.Written[0];
        aggregateType.Should().Be("LoyaltyAccount");
        aggregateId.Should().Be(result.Value.Id);
        aggregateId.Should().NotBe(Guid.Empty);
        eventType.Should().Be(nameof(LoyaltyAccountCreated));
        var evt = (LoyaltyAccountCreated)payload;
        evt.CustomerId.Should().Be(customer.Id);
        evt.LoyaltyAccountId.Should().Be(result.Value.Id);
        evt.TenantId.Should().Be(world.TenantId);
        world.Uow.SaveChangesCalls.Should().Be(1);
    }

    [Fact]
    public async Task EnrollLoyaltyAccount_UnknownCustomer_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.EnrollLoyaltyAccountHandler().Handle(
            new EnrollLoyaltyAccountCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task EnrollLoyaltyAccount_InactiveCustomer_ReturnsValidation()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        await world.DeactivateCustomerHandler().Handle(
            new DeactivateCustomerCommand(customer.Id), CancellationToken.None);

        var result = await world.EnrollLoyaltyAccountHandler().Handle(
            new EnrollLoyaltyAccountCommand(customer.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Accounts.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task EnrollLoyaltyAccount_SecondEnrolment_ReturnsConflict()
    {
        var world = new World();
        var (customer, _) = world.SeedEnrolledCustomer("CUST-1001");

        var result = await world.EnrollLoyaltyAccountHandler().Handle(
            new EnrollLoyaltyAccountCommand(customer.Id), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("conflict");
        world.Accounts.Items.Should().ContainSingle();
    }

    // ------------------------------------------------------------------
    // EarnPoints.
    // ------------------------------------------------------------------

    [Fact]
    public async Task EarnPoints_Succeeds_AddsBalance_RecordsEarnTxn_EmitsEvent()
    {
        var world = new World();
        var saleId = Guid.NewGuid();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001");

        var result = await world.EarnPointsHandler().Handle(
            new EarnPointsCommand(account.Id, new EarnPointsRequest(100, saleId)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.PointsBalance.Should().Be(100);
        account.PointsBalance.Should().Be(100);
        world.Transactions.Items.Should().ContainSingle();
        var txn = world.Transactions.Items[0];
        txn.LoyaltyAccountId.Should().Be(account.Id);
        txn.PointsDelta.Should().Be(100);
        txn.TxnType.Should().Be(LoyaltyTransaction.Earn);
        txn.SaleId.Should().Be(saleId);
        var earned = world.Outbox.Written
            .Select(w => w.Payload).OfType<LoyaltyPointsEarned>().Single();
        earned.LoyaltyAccountId.Should().Be(account.Id);
        earned.SaleId.Should().Be(saleId);
        earned.Points.Should().Be(100);
        earned.Balance.Should().Be(100);
        world.Outbox.Written
            .Single(w => w.EventType == nameof(LoyaltyPointsEarned))
            .AggregateId.Should().Be(account.Id);
    }

    [Fact]
    public async Task EarnPoints_TierChange_EmitsLoyaltyTierChanged()
    {
        var world = new World();
        world.SeedTier("BRONZE", 0, 1.0m);
        world.SeedTier("SILVER", 100, 1.5m);
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001");

        var result = await world.EarnPointsHandler().Handle(
            new EarnPointsCommand(account.Id, new EarnPointsRequest(100, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Tier.Should().Be("SILVER");
        result.Value.PointsBalance.Should().Be(100);
        var changed = world.Outbox.Written
            .Select(w => w.Payload).OfType<LoyaltyTierChanged>().Single();
        changed.OldTier.Should().BeNull();
        changed.NewTier.Should().Be("SILVER");
        changed.PointsBalance.Should().Be(100);
    }

    [Fact]
    public async Task EarnPoints_NoTierChange_NoTierChangedEvent()
    {
        var world = new World();
        world.SeedTier("BRONZE", 0, 1.0m);
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001");

        // First earn moves null -> BRONZE (a tier change); the second earn
        // stays in BRONZE, so no further LoyaltyTierChanged is written.
        await world.EarnPointsHandler().Handle(
            new EarnPointsCommand(account.Id, new EarnPointsRequest(50, null)),
            CancellationToken.None);
        world.Outbox.Written.Clear();

        var result = await world.EarnPointsHandler().Handle(
            new EarnPointsCommand(account.Id, new EarnPointsRequest(10, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Tier.Should().Be("BRONZE");
        world.Outbox.Written.Should().ContainSingle();
        world.Outbox.Written[0].EventType.Should().Be(nameof(LoyaltyPointsEarned));
    }

    [Fact]
    public async Task EarnPoints_UnknownAccount_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.EarnPointsHandler().Handle(
            new EarnPointsCommand(Guid.NewGuid(), new EarnPointsRequest(100, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task EarnPoints_InactiveCustomer_ReturnsValidation_NoTxn()
    {
        var world = new World();
        var (customer, account) = world.SeedEnrolledCustomer("CUST-1001");
        await world.DeactivateCustomerHandler().Handle(
            new DeactivateCustomerCommand(customer.Id), CancellationToken.None);

        var result = await world.EarnPointsHandler().Handle(
            new EarnPointsCommand(account.Id, new EarnPointsRequest(100, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Transactions.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task EarnPoints_ZeroPoints_ReturnsFailure()
    {
        var world = new World();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001");

        var result = await world.EarnPointsHandler().Handle(
            new EarnPointsCommand(account.Id, new EarnPointsRequest(0, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Transactions.Items.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // RedeemPoints.
    // ------------------------------------------------------------------

    [Fact]
    public async Task RedeemPoints_Succeeds_RecordsRedeemTxn_NegativeDelta()
    {
        var world = new World();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);

        var result = await world.RedeemPointsHandler().Handle(
            new RedeemPointsCommand(account.Id, new RedeemPointsRequest(40, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.PointsBalance.Should().Be(60);
        world.Transactions.Items.Should().ContainSingle();
        var txn = world.Transactions.Items[0];
        txn.PointsDelta.Should().Be(-40);
        txn.TxnType.Should().Be(LoyaltyTransaction.Redeem);
        var redeemed = world.Outbox.Written
            .Select(w => w.Payload).OfType<LoyaltyPointsRedeemed>().Single();
        redeemed.Points.Should().Be(40);
        redeemed.Balance.Should().Be(60);
    }

    [Fact]
    public async Task RedeemPoints_MoreThanBalance_ReturnsValidation_NoTxn_BalanceUnchanged()
    {
        var world = new World();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);

        var result = await world.RedeemPointsHandler().Handle(
            new RedeemPointsCommand(account.Id, new RedeemPointsRequest(101, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        account.PointsBalance.Should().Be(100);
        world.Transactions.Items.Should().BeEmpty();
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task RedeemPoints_ExactBalance_Succeeds_ToZero()
    {
        var world = new World();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);

        var result = await world.RedeemPointsHandler().Handle(
            new RedeemPointsCommand(account.Id, new RedeemPointsRequest(100, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.PointsBalance.Should().Be(0);
    }

    [Fact]
    public async Task RedeemPoints_UnknownAccount_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.RedeemPointsHandler().Handle(
            new RedeemPointsCommand(Guid.NewGuid(), new RedeemPointsRequest(10, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task RedeemPoints_InactiveCustomer_ReturnsValidation()
    {
        var world = new World();
        var (customer, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);
        await world.DeactivateCustomerHandler().Handle(
            new DeactivateCustomerCommand(customer.Id), CancellationToken.None);

        var result = await world.RedeemPointsHandler().Handle(
            new RedeemPointsCommand(account.Id, new RedeemPointsRequest(10, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Transactions.Items.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // AdjustPoints.
    // ------------------------------------------------------------------

    [Fact]
    public async Task AdjustPoints_PositiveDelta_Succeeds_RecordsAdjustTxn()
    {
        var world = new World();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);

        var result = await world.AdjustPointsHandler().Handle(
            new AdjustPointsCommand(account.Id, new AdjustPointsRequest(25, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.PointsBalance.Should().Be(125);
        world.Transactions.Items.Should().ContainSingle();
        world.Transactions.Items[0].PointsDelta.Should().Be(25);
        world.Transactions.Items[0].TxnType.Should().Be(LoyaltyTransaction.Adjust);
        var adjusted = world.Outbox.Written
            .Select(w => w.Payload).OfType<LoyaltyPointsAdjusted>().Single();
        adjusted.PointsDelta.Should().Be(25);
        adjusted.Balance.Should().Be(125);
    }

    [Fact]
    public async Task AdjustPoints_NegativeDeltaWithinBalance_Succeeds()
    {
        var world = new World();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);

        var result = await world.AdjustPointsHandler().Handle(
            new AdjustPointsCommand(account.Id, new AdjustPointsRequest(-40, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.PointsBalance.Should().Be(60);
        world.Transactions.Items[0].PointsDelta.Should().Be(-40);
    }

    [Fact]
    public async Task AdjustPoints_ZeroDelta_ReturnsFailure()
    {
        var world = new World();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);

        var result = await world.AdjustPointsHandler().Handle(
            new AdjustPointsCommand(account.Id, new AdjustPointsRequest(0, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        world.Transactions.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AdjustPoints_BelowZero_ReturnsValidation_BalanceUnchanged()
    {
        var world = new World();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);

        var result = await world.AdjustPointsHandler().Handle(
            new AdjustPointsCommand(account.Id, new AdjustPointsRequest(-101, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        account.PointsBalance.Should().Be(100);
        world.Transactions.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AdjustPoints_UnknownAccount_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.AdjustPointsHandler().Handle(
            new AdjustPointsCommand(Guid.NewGuid(), new AdjustPointsRequest(10, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // ExpirePoints.
    // ------------------------------------------------------------------

    [Fact]
    public async Task ExpirePoints_Succeeds_RecordsExpireTxn_NegativeDelta_EmitsExpired()
    {
        var world = new World();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);

        var result = await world.ExpirePointsHandler().Handle(
            new ExpirePointsCommand(account.Id, new ExpirePointsRequest(30, null)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.PointsBalance.Should().Be(70);
        world.Transactions.Items.Should().ContainSingle();
        var txn = world.Transactions.Items[0];
        // Slice 10: expiry is its own EXPIRE type + LoyaltyPointsExpired.
        txn.PointsDelta.Should().Be(-30);
        txn.TxnType.Should().Be(LoyaltyTransaction.Expire);
        var expired = world.Outbox.Written
            .Select(w => w.Payload).OfType<LoyaltyPointsExpired>().Single();
        expired.Points.Should().Be(30);
        expired.Balance.Should().Be(70);
    }

    [Fact]
    public async Task ExpirePoints_MoreThanBalance_ReturnsValidation()
    {
        var world = new World();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);

        var result = await world.ExpirePointsHandler().Handle(
            new ExpirePointsCommand(account.Id, new ExpirePointsRequest(101, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        account.PointsBalance.Should().Be(100);
        world.Transactions.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task ExpirePoints_UnknownAccount_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.ExpirePointsHandler().Handle(
            new ExpirePointsCommand(Guid.NewGuid(), new ExpirePointsRequest(10, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ExpirePoints_InactiveCustomer_ReturnsValidation()
    {
        var world = new World();
        var (customer, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);
        await world.DeactivateCustomerHandler().Handle(
            new DeactivateCustomerCommand(customer.Id), CancellationToken.None);

        var result = await world.ExpirePointsHandler().Handle(
            new ExpirePointsCommand(account.Id, new ExpirePointsRequest(10, null)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("validation");
        world.Transactions.Items.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // Loyalty tiers.
    // ------------------------------------------------------------------

    [Fact]
    public async Task CreateLoyaltyTier_Succeeds_NoEvent()
    {
        var world = new World();

        var result = await world.CreateLoyaltyTierHandler().Handle(
            new CreateLoyaltyTierCommand(new CreateLoyaltyTierRequest("SILVER", 100, 1.5m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("SILVER");
        result.Value.MinPoints.Should().Be(100);
        result.Value.Multiplier.Should().Be(1.5m);
        world.Outbox.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateLoyaltyTier_DuplicateName_Allowed_NoUniqueInDdl()
    {
        var world = new World();
        await world.CreateLoyaltyTierHandler().Handle(
            new CreateLoyaltyTierCommand(new CreateLoyaltyTierRequest("SILVER", 100, 1.5m)),
            CancellationToken.None);

        var second = await world.CreateLoyaltyTierHandler().Handle(
            new CreateLoyaltyTierCommand(new CreateLoyaltyTierRequest("SILVER", 200, 2.0m)),
            CancellationToken.None);

        second.IsSuccess.Should().BeTrue();
        world.Tiers.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task UpdateLoyaltyTier_Succeeds()
    {
        var world = new World();
        var tier = world.SeedTier("SILVER", 100, 1.5m);

        var result = await world.UpdateLoyaltyTierHandler().Handle(
            new UpdateLoyaltyTierCommand(tier.Id,
                new UpdateLoyaltyTierRequest("GOLD", 500, 2.0m)),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Name.Should().Be("GOLD");
        result.Value.MinPoints.Should().Be(500);
    }

    [Fact]
    public async Task UpdateLoyaltyTier_UnknownTier_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.UpdateLoyaltyTierHandler().Handle(
            new UpdateLoyaltyTierCommand(Guid.NewGuid(),
                new UpdateLoyaltyTierRequest("GOLD", 500, 2.0m)),
            CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task DeleteLoyaltyTier_Succeeds_AccountsKeepTierText()
    {
        var world = new World();
        var tier = world.SeedTier("SILVER", 100, 1.5m);
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);
        account.SetTier("SILVER");

        var result = await world.DeleteLoyaltyTierHandler().Handle(
            new DeleteLoyaltyTierCommand(tier.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        world.Tiers.Items.Should().BeEmpty();
        // Tier is denormalised text on the account, not a foreign key.
        account.Tier.Should().Be("SILVER");
    }

    [Fact]
    public async Task DeleteLoyaltyTier_UnknownTier_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.DeleteLoyaltyTierHandler().Handle(
            new DeleteLoyaltyTierCommand(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    // ------------------------------------------------------------------
    // Transactions are append-only: earns add rows, never rewrite them.
    // ------------------------------------------------------------------

    [Fact]
    public async Task EarnPoints_Twice_TwoTxnRows_FirstRowUnchanged()
    {
        var world = new World();
        var saleId = Guid.NewGuid();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001");

        await world.EarnPointsHandler().Handle(
            new EarnPointsCommand(account.Id, new EarnPointsRequest(100, saleId)),
            CancellationToken.None);
        await world.EarnPointsHandler().Handle(
            new EarnPointsCommand(account.Id, new EarnPointsRequest(50, null)),
            CancellationToken.None);

        world.Transactions.Items.Should().HaveCount(2);
        world.Transactions.Items[0].PointsDelta.Should().Be(100);
        world.Transactions.Items[0].SaleId.Should().Be(saleId);
        world.Transactions.Items[0].TxnType.Should().Be(LoyaltyTransaction.Earn);
        world.Transactions.Items[1].PointsDelta.Should().Be(50);
        account.PointsBalance.Should().Be(150);
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public async Task GetCustomerById_Found_ReturnsCustomer()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");

        var result = await world.GetCustomerByIdHandler().Handle(
            new GetCustomerByIdQuery(customer.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(customer.Id);
        result.Value.Code.Should().Be("CUST-1001");
    }

    [Fact]
    public async Task GetCustomerById_Unknown_ReturnsNotFound()
    {
        var world = new World();

        var result = await world.GetCustomerByIdHandler().Handle(
            new GetCustomerByIdQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListCustomers_FiltersByStatus_AndSearch()
    {
        var world = new World();
        var customer1 = world.SeedCustomer("CUST-1001", phone: "9876543210");
        var customer2 = world.SeedCustomer("CUST-1002", email: "arjun@example.com");
        var customer3 = world.SeedCustomer("CUST-1003");
        await world.DeactivateCustomerHandler().Handle(
            new DeactivateCustomerCommand(customer3.Id), CancellationToken.None);

        var byStatus = await world.ListCustomersHandler().Handle(
            new ListCustomersQuery(new PaginationParams(1, 20), Domain.Customer.Inactive, null),
            CancellationToken.None);
        byStatus.IsSuccess.Should().BeTrue();
        byStatus.Value!.Total.Should().Be(1);
        byStatus.Value.Items[0].Id.Should().Be(customer3.Id);

        var byCode = await world.ListCustomersHandler().Handle(
            new ListCustomersQuery(new PaginationParams(1, 20), null, "CUST-1002"),
            CancellationToken.None);
        byCode.Value!.Total.Should().Be(1);
        byCode.Value.Items[0].Id.Should().Be(customer2.Id);

        var byPhone = await world.ListCustomersHandler().Handle(
            new ListCustomersQuery(new PaginationParams(1, 20), null, "9876543210"),
            CancellationToken.None);
        byPhone.Value!.Total.Should().Be(1);
        byPhone.Value.Items[0].Id.Should().Be(customer1.Id);

        var byEmail = await world.ListCustomersHandler().Handle(
            new ListCustomersQuery(new PaginationParams(1, 20), null, "arjun@example.com"),
            CancellationToken.None);
        byEmail.Value!.Total.Should().Be(1);
        byEmail.Value.Items[0].Id.Should().Be(customer2.Id);
    }

    [Fact]
    public async Task ListCustomers_Pages()
    {
        var world = new World();
        world.SeedCustomer("CUST-1001");
        world.SeedCustomer("CUST-1002");
        world.SeedCustomer("CUST-1003");

        var page1 = await world.ListCustomersHandler().Handle(
            new ListCustomersQuery(new PaginationParams(1, 2), null, null),
            CancellationToken.None);
        page1.Value!.Total.Should().Be(3);
        page1.Value.Items.Should().HaveCount(2);

        var page2 = await world.ListCustomersHandler().Handle(
            new ListCustomersQuery(new PaginationParams(2, 2), null, null),
            CancellationToken.None);
        page2.Value!.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task GetCustomerAddressById_Found_AndNotFound()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        var address = world.SeedAddress(customer.Id);

        var found = await world.GetCustomerAddressByIdHandler().Handle(
            new GetCustomerAddressByIdQuery(address.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Id.Should().Be(address.Id);

        var unknown = await world.GetCustomerAddressByIdHandler().Handle(
            new GetCustomerAddressByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListCustomerAddresses_FiltersByType_AndUnknownCustomerIsEmpty()
    {
        var world = new World();
        var customer = world.SeedCustomer("CUST-1001");
        world.SeedAddress(customer.Id, addressType: CustomerAddress.Home);
        var work = world.SeedAddress(customer.Id, addressType: CustomerAddress.Work);

        var byType = await world.ListCustomerAddressesHandler().Handle(
            new ListCustomerAddressesQuery(new PaginationParams(1, 20), customer.Id,
                CustomerAddress.Work),
            CancellationToken.None);
        byType.IsSuccess.Should().BeTrue();
        byType.Value!.Total.Should().Be(1);
        byType.Value.Items[0].Id.Should().Be(work.Id);

        var all = await world.ListCustomerAddressesHandler().Handle(
            new ListCustomerAddressesQuery(new PaginationParams(1, 20), customer.Id, null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(2);

        // The handler does not check the customer exists: an unknown
        // customer lists an empty page, not a 404.
        var unknown = await world.ListCustomerAddressesHandler().Handle(
            new ListCustomerAddressesQuery(new PaginationParams(1, 20), Guid.NewGuid(), null),
            CancellationToken.None);
        unknown.IsSuccess.Should().BeTrue();
        unknown.Value!.Total.Should().Be(0);
    }

    [Fact]
    public async Task GetLoyaltyAccountById_Found_AndNotFound()
    {
        var world = new World();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001");

        var found = await world.GetLoyaltyAccountByIdHandler().Handle(
            new GetLoyaltyAccountByIdQuery(account.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Id.Should().Be(account.Id);

        var unknown = await world.GetLoyaltyAccountByIdHandler().Handle(
            new GetLoyaltyAccountByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task GetLoyaltyAccountByCustomer_Found_AndNotFound()
    {
        var world = new World();
        var (customer, account) = world.SeedEnrolledCustomer("CUST-1001");

        var found = await world.GetLoyaltyAccountByCustomerHandler().Handle(
            new GetLoyaltyAccountByCustomerQuery(customer.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Id.Should().Be(account.Id);

        var unknown = await world.GetLoyaltyAccountByCustomerHandler().Handle(
            new GetLoyaltyAccountByCustomerQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListLoyaltyTransactions_FiltersByType_AndSale_AndUnknownAccountIsEmpty()
    {
        var world = new World();
        var saleId = Guid.NewGuid();
        var (_, account) = world.SeedEnrolledCustomer("CUST-1001", balance: 100);
        await world.EarnPointsHandler().Handle(
            new EarnPointsCommand(account.Id, new EarnPointsRequest(100, saleId)),
            CancellationToken.None);
        await world.RedeemPointsHandler().Handle(
            new RedeemPointsCommand(account.Id, new RedeemPointsRequest(40, null)),
            CancellationToken.None);

        var byType = await world.ListLoyaltyTransactionsHandler().Handle(
            new ListLoyaltyTransactionsQuery(new PaginationParams(1, 20), account.Id,
                LoyaltyTransaction.Redeem, null),
            CancellationToken.None);
        byType.IsSuccess.Should().BeTrue();
        byType.Value!.Total.Should().Be(1);
        byType.Value.Items[0].PointsDelta.Should().Be(-40);

        var bySale = await world.ListLoyaltyTransactionsHandler().Handle(
            new ListLoyaltyTransactionsQuery(new PaginationParams(1, 20), account.Id,
                null, saleId),
            CancellationToken.None);
        bySale.Value!.Total.Should().Be(1);
        bySale.Value.Items[0].TxnType.Should().Be(LoyaltyTransaction.Earn);

        var all = await world.ListLoyaltyTransactionsHandler().Handle(
            new ListLoyaltyTransactionsQuery(new PaginationParams(1, 20), account.Id,
                null, null),
            CancellationToken.None);
        all.Value!.Total.Should().Be(2);

        // The handler does not check the account exists: an unknown
        // account lists an empty page, not a 404.
        var unknown = await world.ListLoyaltyTransactionsHandler().Handle(
            new ListLoyaltyTransactionsQuery(new PaginationParams(1, 20), Guid.NewGuid(),
                null, null),
            CancellationToken.None);
        unknown.IsSuccess.Should().BeTrue();
        unknown.Value!.Total.Should().Be(0);
    }

    [Fact]
    public async Task GetLoyaltyTierById_Found_AndNotFound()
    {
        var world = new World();
        var tier = world.SeedTier("SILVER", 100, 1.5m);

        var found = await world.GetLoyaltyTierByIdHandler().Handle(
            new GetLoyaltyTierByIdQuery(tier.Id), CancellationToken.None);
        found.IsSuccess.Should().BeTrue();
        found.Value!.Name.Should().Be("SILVER");

        var unknown = await world.GetLoyaltyTierByIdHandler().Handle(
            new GetLoyaltyTierByIdQuery(Guid.NewGuid()), CancellationToken.None);
        unknown.IsFailure.Should().BeTrue();
        unknown.Error!.Code.Should().Be("not_found");
    }

    [Fact]
    public async Task ListLoyaltyTiers_Pages()
    {
        var world = new World();
        world.SeedTier("BRONZE", 0, 1.0m);
        world.SeedTier("SILVER", 100, 1.5m);
        world.SeedTier("GOLD", 500, 2.0m);

        var page1 = await world.ListLoyaltyTiersHandler().Handle(
            new ListLoyaltyTiersQuery(new PaginationParams(1, 2)), CancellationToken.None);
        page1.Value!.Total.Should().Be(3);
        page1.Value.Items.Should().HaveCount(2);

        var page2 = await world.ListLoyaltyTiersHandler().Handle(
            new ListLoyaltyTiersQuery(new PaginationParams(2, 2)), CancellationToken.None);
        page2.Value!.Items.Should().ContainSingle();
    }

    // ------------------------------------------------------------------
    // World.
    // ------------------------------------------------------------------

    private sealed class World
    {
        public FakeDatabase Db { get; } = new();
        public Guid TenantId { get; } = Guid.NewGuid();
        public RecordingOutboxWriter Outbox { get; } = new();
        public FakeUnitOfWork Uow { get; }

        public FakeCustomerRepository Customers { get; }
        public FakeLoyaltyAccountRepository Accounts { get; }
        public FakeLoyaltyTransactionRepository Transactions { get; }
        public FakeLoyaltyTierRepository Tiers { get; }
        public FakeCustomerAddressRepository Addresses { get; }
        public FakeLoyaltyPointsLotRepository Lots { get; }
        public FakeCustomerAuditLogRepository Audit { get; }
        private int _seedPhoneCounter;

        public World()
        {
            Customers = new FakeCustomerRepository(Db.Customers);
            Accounts = new FakeLoyaltyAccountRepository(Db.Accounts);
            Transactions = new FakeLoyaltyTransactionRepository(Db.Transactions);
            Tiers = new FakeLoyaltyTierRepository(Db.Tiers);
            Addresses = new FakeCustomerAddressRepository(Db.Addresses);
            Lots = new FakeLoyaltyPointsLotRepository(Db.Lots);
            Audit = new FakeCustomerAuditLogRepository(Db.Audit);
            Uow = new FakeUnitOfWork();
            Uow.RegisterFlush(Customers.Flush);
            Uow.RegisterFlush(Accounts.Flush);
            Uow.RegisterFlush(Transactions.Flush);
            Uow.RegisterFlush(Tiers.Flush);
            Uow.RegisterFlush(Addresses.Flush);
            Uow.RegisterFlush(Lots.Flush);
            Uow.RegisterFlush(Audit.Flush);
        }

        public ITenantProvider Tenant => new FixedTenantProvider(TenantId);

        // -- handler factories -------------------------------------------

        public CreateCustomerCommandHandler CreateCustomerHandler() =>
            new(Customers, Uow, Outbox, Tenant, new CustomerIdentityOptions());
        public UpdateCustomerCommandHandler UpdateCustomerHandler() =>
            new(Customers, Uow, new CustomerIdentityOptions());
        public DeleteCustomerCommandHandler DeleteCustomerHandler() =>
            new(Customers, Accounts, Addresses, Uow);
        public ActivateCustomerCommandHandler ActivateCustomerHandler() =>
            new(Customers, Uow);
        public DeactivateCustomerCommandHandler DeactivateCustomerHandler() =>
            new(Customers, Uow);

        public CreateCustomerAddressCommandHandler CreateCustomerAddressHandler() =>
            new(Customers, Addresses, Uow);
        public UpdateCustomerAddressCommandHandler UpdateCustomerAddressHandler() =>
            new(Addresses, Uow);
        public DeleteCustomerAddressCommandHandler DeleteCustomerAddressHandler() =>
            new(Addresses, Uow);
        public SetDefaultCustomerAddressCommandHandler SetDefaultCustomerAddressHandler() =>
            new(Addresses, Uow);

        public EnrollLoyaltyAccountCommandHandler EnrollLoyaltyAccountHandler() =>
            new(Customers, Accounts, Uow, Outbox, Tenant);
        public LoyaltyPostingService Posting() => new(Customers, Accounts,
            Transactions, Lots, Tiers, Audit, Outbox, Tenant, new LoyaltyOptions());
        public EarnPointsCommandHandler EarnPointsHandler() =>
            new(Accounts, Customers, Posting(), Uow);
        public RedeemPointsCommandHandler RedeemPointsHandler() =>
            new(Accounts, Customers, Posting(), Uow);
        public AdjustPointsCommandHandler AdjustPointsHandler() =>
            new(Accounts, Customers, Posting(), Uow);
        public ExpirePointsCommandHandler ExpirePointsHandler() =>
            new(Accounts, Customers, Posting(), Uow);

        public CreateLoyaltyTierCommandHandler CreateLoyaltyTierHandler() =>
            new(Tiers, Uow);
        public UpdateLoyaltyTierCommandHandler UpdateLoyaltyTierHandler() =>
            new(Tiers, Uow);
        public DeleteLoyaltyTierCommandHandler DeleteLoyaltyTierHandler() =>
            new(Tiers, Uow);

        public GetCustomerByIdQueryHandler GetCustomerByIdHandler() => new(Customers);
        public ListCustomersQueryHandler ListCustomersHandler() => new(Customers);
        public GetCustomerAddressByIdQueryHandler GetCustomerAddressByIdHandler() =>
            new(Addresses);
        public ListCustomerAddressesQueryHandler ListCustomerAddressesHandler() =>
            new(Addresses);
        public GetLoyaltyAccountByIdQueryHandler GetLoyaltyAccountByIdHandler() =>
            new(Accounts);
        public GetLoyaltyAccountByCustomerQueryHandler GetLoyaltyAccountByCustomerHandler() =>
            new(Accounts);
        public ListLoyaltyTransactionsQueryHandler ListLoyaltyTransactionsHandler() =>
            new(Transactions);
        public GetLoyaltyTierByIdQueryHandler GetLoyaltyTierByIdHandler() => new(Tiers);
        public ListLoyaltyTiersQueryHandler ListLoyaltyTiersHandler() => new(Tiers);

        // -- seeds ---------------------------------------------------------

        public Domain.Customer SeedCustomer(string code, string? phone = null, string? email = null)
        {
            // Phone-first identity: every seed gets a unique valid mobile.
            phone ??= $"98{++_seedPhoneCounter:D8}";
            var customer = Domain.Customer.Create(code, "Meera Joshi", phone, email, null).Value!;
            Customers.Seed(customer);
            return customer;
        }

        public LoyaltyAccount SeedAccount(Guid customerId, int balance = 0, string? tier = null)
        {
            var account = LoyaltyAccount.Create(customerId).Value!;
            if (balance > 0)
            {
                account.EarnPoints(balance);
            }

            if (tier is not null)
            {
                account.SetTier(tier);
            }

            Accounts.Seed(account);
            return account;
        }

        public (Domain.Customer Customer, LoyaltyAccount Account) SeedEnrolledCustomer(
            string code, int balance = 0)
        {
            var customer = SeedCustomer(code);
            var account = SeedAccount(customer.Id, balance);
            return (customer, account);
        }

        public LoyaltyTier SeedTier(string name, int minPoints, decimal multiplier)
        {
            var tier = LoyaltyTier.Create(name, minPoints, multiplier).Value!;
            Tiers.Seed(tier);
            return tier;
        }

        public CustomerAddress SeedAddress(Guid customerId,
            string addressType = CustomerAddress.Home, bool isDefault = false)
        {
            var address = CustomerAddress.Create(customerId, addressType,
                "{\"city\":\"Mumbai\"}", isDefault).Value!;
            Addresses.Seed(address);
            return address;
        }
    }
}

/// <summary>
/// The shared in-memory store behind the fake repositories: one list per
/// aggregate, so cross-aggregate lookups see the same rows the test seeded,
/// exactly like one DbContext would.
/// </summary>
internal sealed class FakeDatabase
{
    public List<Domain.Customer> Customers { get; } = new();
    public List<LoyaltyAccount> Accounts { get; } = new();
    public List<LoyaltyTransaction> Transactions { get; } = new();
    public List<LoyaltyTier> Tiers { get; } = new();
    public List<CustomerAddress> Addresses { get; } = new();
    public List<LoyaltyPointsLot> Lots { get; } = new();
    public List<CustomerAuditLog> Audit { get; } = new();
    public List<CustomerSegment> Segments { get; } = new();
    public List<Campaign> Campaigns { get; } = new();
    public List<Coupon> Coupons { get; } = new();
    public List<CustomerCreditAccount> CreditAccounts { get; } = new();
    public List<CustomerCreditTransaction> CreditTxns { get; } = new();
}

/// <summary>
/// Generic in-memory stand-in for <see cref="IRepository{T}"/>.
/// Mirrors the EF behaviour the handlers rely on: Add assigns a Guid id when
/// the entity has none yet (EF Core generates Guid keys on Add), ListAsync
/// filters, orders deterministically (CreatedAt, then Id) and pages.
/// TenantId is NOT stamped here — the DbContext owns stamping in production.
///
/// One deliberate EF behaviour is staged, not immediate: <see cref="Add"/>
/// holds the entity in a pending list until <see cref="Flush"/> (called by
/// the fake unit of work's SaveChangesAsync), because EF Core queries do
/// not see entities added but not yet saved. <see cref="Remove"/> takes
/// effect immediately (EF Core queries exclude Deleted entities), and
/// <see cref="Seed"/> bypasses staging for test seeds.
/// </summary>
internal class InMemoryRepository<T> : IRepository<T> where T : class
{
    private readonly List<T> _store;
    private readonly List<T> _pending = new();

    public InMemoryRepository() : this(new List<T>())
    {
    }

    public InMemoryRepository(List<T> store)
    {
        _store = store;
    }

    public IReadOnlyList<T> Items => _store;

    public void Seed(T entity)
    {
        _store.Add(entity);
    }

    public void Flush()
    {
        foreach (var entity in _pending)
        {
            _store.Add(entity);
        }

        _pending.Clear();
    }

    public Task<T?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var found = _store.FirstOrDefault(e => ReadId(e) == id);
        return Task.FromResult(found);
    }

    public Task<bool> ExistsAsync(
        Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        return Task.FromResult(_store.Any(predicate.Compile()));
    }

    public Task<PagedResult<T>> ListAsync(
        Expression<Func<T, bool>>? predicate, PaginationParams paging,
        CancellationToken ct = default)
    {
        IEnumerable<T> query = _store;
        if (predicate is not null)
        {
            var compiled = predicate.Compile();
            query = query.Where(compiled);
        }

        var ordered = query
            .OrderBy(ReadCreatedAt)
            .ThenBy(ReadId)
            .ToList();
        var page = paging.NormalizedPage;
        var pageSize = paging.NormalizedPageSize;
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new PagedResult<T>(items, page, pageSize, ordered.Count));
    }

    public void Add(T entity)
    {
        if (ReadId(entity) == Guid.Empty)
        {
            WriteId(entity, Guid.NewGuid());
        }

        _pending.Add(entity);
    }

    public void Remove(T entity)
    {
        _store.Remove(entity);
        _pending.Remove(entity);
    }

    private static Guid ReadId(T entity)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name} has no Id property.");
        return (Guid)prop.GetValue(entity)!;
    }

    private static void WriteId(T entity, Guid id)
    {
        var prop = typeof(T).GetProperty("Id")
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        var setter = prop.GetSetMethod(nonPublic: true)
            ?? throw new InvalidOperationException($"{typeof(T).Name}.Id has no setter.");
        setter.Invoke(entity, new object[] { id });
    }

    private static DateTimeOffset ReadCreatedAt(T entity)
    {
        var prop = typeof(T).GetProperty("CreatedAt");
        return prop is null ? DateTimeOffset.MinValue : (DateTimeOffset)prop.GetValue(entity)!;
    }
}

/// <summary>
/// One fake per aggregate interface: the aggregate interfaces are empty
/// extensions of IRepository&lt;T&gt;, so each fake is just the generic
/// in-memory repository typed to that aggregate's interface — except the two
/// interfaces that add a lookup (ICustomerRepository.GetByCodeAsync,
/// ILoyaltyAccountRepository.GetByCustomerIdAsync), which the fakes
/// implement by scanning the same in-memory store.
/// </summary>
internal sealed class FakeCustomerRepository : InMemoryRepository<Domain.Customer>, ICustomerRepository
{
    public FakeCustomerRepository(List<Domain.Customer> store) : base(store)
    {
    }

    public Task<Domain.Customer?> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        return Task.FromResult(Items.FirstOrDefault(c => c.Code == code));
    }

    public Task<Domain.Customer?> GetByPhoneAsync(string normalizedPhone,
        CancellationToken ct = default)
    {
        return Task.FromResult(Items.FirstOrDefault(c => c.Phone == normalizedPhone
            && (c.Status == Domain.Customer.Active
                || c.Status == Domain.Customer.Inactive)));
    }
}

internal sealed class FakeLoyaltyAccountRepository : InMemoryRepository<LoyaltyAccount>,
    ILoyaltyAccountRepository
{
    public FakeLoyaltyAccountRepository(List<LoyaltyAccount> store) : base(store)
    {
    }

    public Task<LoyaltyAccount?> GetByCustomerIdAsync(Guid customerId,
        CancellationToken ct = default)
    {
        return Task.FromResult(Items.FirstOrDefault(a => a.CustomerId == customerId));
    }
}

internal sealed class FakeLoyaltyTransactionRepository
    : InMemoryRepository<LoyaltyTransaction>, ILoyaltyTransactionRepository
{
    public FakeLoyaltyTransactionRepository(List<LoyaltyTransaction> store) : base(store)
    {
    }

    public Task<LoyaltyTransaction?> GetByIdempotencyKeyAsync(string idempotencyKey,
        CancellationToken ct = default)
    {
        return Task.FromResult(Items.FirstOrDefault(
            t => t.IdempotencyKey == idempotencyKey));
    }
}

internal sealed class FakeLoyaltyPointsLotRepository
    : InMemoryRepository<LoyaltyPointsLot>, ILoyaltyPointsLotRepository
{
    public FakeLoyaltyPointsLotRepository(List<LoyaltyPointsLot> store) : base(store)
    {
    }

    public Task<IReadOnlyList<LoyaltyPointsLot>> ListOpenByAccountAsync(Guid accountId,
        CancellationToken ct = default)
    {
        return Task.FromResult<IReadOnlyList<LoyaltyPointsLot>>(Items
            .Where(l => l.LoyaltyAccountId == accountId && l.RemainingPoints > 0)
            .OrderBy(l => l.ExpiresAt).ThenBy(l => l.CreatedAt).ToList());
    }

    public Task<IReadOnlyList<LoyaltyPointsLot>> ListExpiredOpenAsync(DateTimeOffset now,
        int take, CancellationToken ct = default)
    {
        return Task.FromResult<IReadOnlyList<LoyaltyPointsLot>>(Items
            .Where(l => l.RemainingPoints > 0 && l.ExpiresAt <= now)
            .OrderBy(l => l.ExpiresAt).Take(take).ToList());
    }
}

internal sealed class FakeCustomerAuditLogRepository
    : InMemoryRepository<CustomerAuditLog>, ICustomerAuditLogRepository
{
    public FakeCustomerAuditLogRepository(List<CustomerAuditLog> store) : base(store)
    {
    }
}

internal sealed class FakeCustomerSegmentRepository
    : InMemoryRepository<CustomerSegment>, ICustomerSegmentRepository
{
    public FakeCustomerSegmentRepository(List<CustomerSegment> store) : base(store)
    {
    }
}

internal sealed class FakeCampaignRepository
    : InMemoryRepository<Campaign>, ICampaignRepository
{
    public FakeCampaignRepository(List<Campaign> store) : base(store)
    {
    }
}

internal sealed class FakeCouponRepository
    : InMemoryRepository<Coupon>, ICouponRepository
{
    public FakeCouponRepository(List<Coupon> store) : base(store)
    {
    }

    public Task<Coupon?> GetByCodeAsync(string code, CancellationToken ct = default)
    {
        return Task.FromResult(Items.FirstOrDefault(c => c.Code == code));
    }
}

internal sealed class FakeCustomerCreditAccountRepository
    : InMemoryRepository<CustomerCreditAccount>, ICustomerCreditAccountRepository
{
    public FakeCustomerCreditAccountRepository(List<CustomerCreditAccount> store)
        : base(store)
    {
    }

    public Task<CustomerCreditAccount?> GetByCustomerIdAsync(Guid customerId,
        CancellationToken ct = default)
    {
        return Task.FromResult(Items.FirstOrDefault(a => a.CustomerId == customerId));
    }
}

internal sealed class FakeCustomerCreditTransactionRepository
    : InMemoryRepository<CustomerCreditTransaction>,
      ICustomerCreditTransactionRepository
{
    public FakeCustomerCreditTransactionRepository(
        List<CustomerCreditTransaction> store) : base(store)
    {
    }

    public Task<CustomerCreditTransaction?> GetByIdempotencyKeyAsync(
        string idempotencyKey, CancellationToken ct = default)
    {
        return Task.FromResult(Items.FirstOrDefault(
            t => t.IdempotencyKey == idempotencyKey));
    }
}

internal sealed class FakeInboxStore : IInboxStore
{
    private readonly HashSet<string> _seen = new();

    public Task<bool> TryRecordAsync(string eventId, Guid tenantId,
        CancellationToken ct = default)
    {
        return Task.FromResult(_seen.Add(eventId));
    }
}

internal sealed class FakeLoyaltyTierRepository : InMemoryRepository<LoyaltyTier>,
    ILoyaltyTierRepository
{
    public FakeLoyaltyTierRepository(List<LoyaltyTier> store) : base(store)
    {
    }
}

internal sealed class FakeCustomerAddressRepository : InMemoryRepository<CustomerAddress>,
    ICustomerAddressRepository
{
    public FakeCustomerAddressRepository(List<CustomerAddress> store) : base(store)
    {
    }
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCalls { get; private set; }

    private readonly List<Action> _flush = new();

    public void RegisterFlush(Action flush) => _flush.Add(flush);

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveChangesCalls++;
        foreach (var flush in _flush)
        {
            flush();
        }

        return Task.FromResult(1);
    }
}

internal sealed class RecordingOutboxWriter : IOutboxWriter
{
    public List<(string AggregateType, Guid AggregateId, string EventType, object Payload)> Written { get; } = new();

    public Task AddAsync(
        string aggregateType, Guid aggregateId, string eventType, object payload,
        CancellationToken ct = default)
    {
        Written.Add((aggregateType, aggregateId, eventType, payload));
        return Task.CompletedTask;
    }
}
