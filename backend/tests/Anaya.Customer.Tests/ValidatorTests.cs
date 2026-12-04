using Anaya.Customer.Application;
using Anaya.Customer.Application.Commands.CustomerAddresses;
using Anaya.Customer.Application.Commands.Customers;
using Anaya.Customer.Application.Commands.LoyaltyAccounts;
using Anaya.Customer.Application.Commands.LoyaltyTiers;
using Anaya.Customer.Application.Queries.CustomerAddresses;
using Anaya.Customer.Application.Queries.Customers;
using Anaya.Customer.Application.Queries.LoyaltyAccounts;
using Anaya.Customer.Application.Queries.LoyaltyTiers;
using Anaya.Customer.Domain;
using Anaya.Shared.Kernel;
using FluentAssertions;
using FluentValidation;
using Xunit;

namespace Anaya.Customer.Tests;

/// <summary>
/// One valid + one invalid case per validator (17 commands + 9 queries =
/// 26). Validators mirror the domain invariants and the DDL CHECK values;
/// uniqueness and state are checked in handlers, never here. Nested rules
/// report PropertyName as Request.&lt;field&gt; — the "Request." prefix is
/// asserted wherever a *Request record is involved, because the Api's 400
/// responses surface these names to clients.
/// </summary>
public sealed class ValidatorTests
{
    private static void Valid<T>(IValidator<T> validator, T instance) =>
        validator.Validate(instance).IsValid.Should().BeTrue();

    private static void Invalid<T>(IValidator<T> validator, T instance, string propertyName) =>
        validator.Validate(instance).Errors.Should()
            .Contain(e => e.PropertyName == propertyName);

    private static CreateCustomerRequest ValidCreateRequest(string code = "CUST-1001") =>
        new(code, "Meera Joshi", "9876543210", "meera@example.com", null);

    // ------------------------------------------------------------------
    // Customer commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateCustomer_Valid_And_Invalid()
    {
        var validator = new CreateCustomerCommandValidator();
        Valid(validator, new CreateCustomerCommand(ValidCreateRequest()));

        Invalid(validator, new CreateCustomerCommand(ValidCreateRequest() with
            { Code = "" }), "Request.Code");
        Invalid(validator, new CreateCustomerCommand(ValidCreateRequest() with
            { Code = new string('C', 65) }), "Request.Code");
        Invalid(validator, new CreateCustomerCommand(ValidCreateRequest() with
            { FullName = "" }), "Request.FullName");
        Invalid(validator, new CreateCustomerCommand(ValidCreateRequest() with
            { FullName = new string('N', 201) }), "Request.FullName");
        Invalid(validator, new CreateCustomerCommand(ValidCreateRequest() with
            { Phone = new string('9', 33) }), "Request.Phone");
        Invalid(validator, new CreateCustomerCommand(ValidCreateRequest() with
            { Email = "not-an-email" }), "Request.Email");
        Invalid(validator, new CreateCustomerCommand(ValidCreateRequest() with
            { Email = new string('e', 201) }), "Request.Email");
        Invalid(validator, new CreateCustomerCommand(ValidCreateRequest() with
            { IdentityKeyType = new string('K', 33) }), "Request.IdentityKeyType");
    }

    [Fact]
    public void UpdateCustomer_Valid_And_Invalid()
    {
        var validator = new UpdateCustomerCommandValidator();
        Valid(validator, new UpdateCustomerCommand(Guid.NewGuid(),
            new UpdateCustomerRequest("Meera J", "9999999999", "meera@example.com", null)));

        Invalid(validator, new UpdateCustomerCommand(Guid.Empty,
            new UpdateCustomerRequest("Meera J", null, null, null)),
            "CustomerId");
        Invalid(validator, new UpdateCustomerCommand(Guid.NewGuid(),
            new UpdateCustomerRequest("", null, null, null)),
            "Request.FullName");
        Invalid(validator, new UpdateCustomerCommand(Guid.NewGuid(),
            new UpdateCustomerRequest(new string('N', 201), null, null, null)),
            "Request.FullName");
        Invalid(validator, new UpdateCustomerCommand(Guid.NewGuid(),
            new UpdateCustomerRequest("Meera J", new string('9', 33), null, null)),
            "Request.Phone");
        Invalid(validator, new UpdateCustomerCommand(Guid.NewGuid(),
            new UpdateCustomerRequest("Meera J", null, "not-an-email", null)),
            "Request.Email");
        Invalid(validator, new UpdateCustomerCommand(Guid.NewGuid(),
            new UpdateCustomerRequest("Meera J", null, null, new string('K', 33))),
            "Request.IdentityKeyType");
    }

    [Fact]
    public void DeleteCustomer_Valid_And_Invalid()
    {
        var validator = new DeleteCustomerCommandValidator();
        Valid(validator, new DeleteCustomerCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteCustomerCommand(Guid.Empty), "CustomerId");
    }

    [Fact]
    public void ActivateCustomer_Valid_And_Invalid()
    {
        var validator = new ActivateCustomerCommandValidator();
        Valid(validator, new ActivateCustomerCommand(Guid.NewGuid()));

        Invalid(validator, new ActivateCustomerCommand(Guid.Empty), "CustomerId");
    }

    [Fact]
    public void DeactivateCustomer_Valid_And_Invalid()
    {
        var validator = new DeactivateCustomerCommandValidator();
        Valid(validator, new DeactivateCustomerCommand(Guid.NewGuid()));

        Invalid(validator, new DeactivateCustomerCommand(Guid.Empty), "CustomerId");
    }

    // ------------------------------------------------------------------
    // Customer address commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateCustomerAddress_Valid_And_Invalid()
    {
        var validator = new CreateCustomerAddressCommandValidator();
        Valid(validator, new CreateCustomerAddressCommand(
            new CreateCustomerAddressRequest(Guid.NewGuid(), CustomerAddress.Home,
                "{\"city\":\"Mumbai\"}", true)));

        Invalid(validator, new CreateCustomerAddressCommand(
            new CreateCustomerAddressRequest(Guid.Empty, CustomerAddress.Home, "{}", false)),
            "Request.CustomerId");
        Invalid(validator, new CreateCustomerAddressCommand(
            new CreateCustomerAddressRequest(Guid.NewGuid(), "POSTAL", "{}", false)),
            "Request.AddressType");
        Invalid(validator, new CreateCustomerAddressCommand(
            new CreateCustomerAddressRequest(Guid.NewGuid(), CustomerAddress.Home, "", false)),
            "Request.Address");
    }

    [Fact]
    public void UpdateCustomerAddress_Valid_And_Invalid()
    {
        var validator = new UpdateCustomerAddressCommandValidator();
        Valid(validator, new UpdateCustomerAddressCommand(Guid.NewGuid(),
            new UpdateCustomerAddressRequest(CustomerAddress.Work, "{\"city\":\"Pune\"}", false)));

        Invalid(validator, new UpdateCustomerAddressCommand(Guid.Empty,
            new UpdateCustomerAddressRequest(CustomerAddress.Work, "{}", false)),
            "CustomerAddressId");
        Invalid(validator, new UpdateCustomerAddressCommand(Guid.NewGuid(),
            new UpdateCustomerAddressRequest("POSTAL", "{}", false)),
            "Request.AddressType");
        Invalid(validator, new UpdateCustomerAddressCommand(Guid.NewGuid(),
            new UpdateCustomerAddressRequest(CustomerAddress.Work, "", false)),
            "Request.Address");
    }

    [Fact]
    public void DeleteCustomerAddress_Valid_And_Invalid()
    {
        var validator = new DeleteCustomerAddressCommandValidator();
        Valid(validator, new DeleteCustomerAddressCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteCustomerAddressCommand(Guid.Empty), "CustomerAddressId");
    }

    [Fact]
    public void SetDefaultCustomerAddress_Valid_And_Invalid()
    {
        var validator = new SetDefaultCustomerAddressCommandValidator();
        Valid(validator, new SetDefaultCustomerAddressCommand(Guid.NewGuid()));

        Invalid(validator, new SetDefaultCustomerAddressCommand(Guid.Empty),
            "CustomerAddressId");
    }

    // ------------------------------------------------------------------
    // Loyalty account commands.
    // ------------------------------------------------------------------

    [Fact]
    public void EnrollLoyaltyAccount_Valid_And_Invalid()
    {
        var validator = new EnrollLoyaltyAccountCommandValidator();
        Valid(validator, new EnrollLoyaltyAccountCommand(Guid.NewGuid()));

        Invalid(validator, new EnrollLoyaltyAccountCommand(Guid.Empty), "CustomerId");
    }

    [Fact]
    public void EarnPoints_Valid_And_Invalid()
    {
        var validator = new EarnPointsCommandValidator();
        Valid(validator, new EarnPointsCommand(Guid.NewGuid(),
            new EarnPointsRequest(100, Guid.NewGuid())));

        Invalid(validator, new EarnPointsCommand(Guid.Empty,
            new EarnPointsRequest(100, null)),
            "LoyaltyAccountId");
        Invalid(validator, new EarnPointsCommand(Guid.NewGuid(),
            new EarnPointsRequest(0, null)),
            "Request.Points");
        Invalid(validator, new EarnPointsCommand(Guid.NewGuid(),
            new EarnPointsRequest(-10, null)),
            "Request.Points");
        Invalid(validator, new EarnPointsCommand(Guid.NewGuid(),
            new EarnPointsRequest(100, Guid.Empty)),
            "Request.SaleId");
    }

    [Fact]
    public void RedeemPoints_Valid_And_Invalid()
    {
        var validator = new RedeemPointsCommandValidator();
        Valid(validator, new RedeemPointsCommand(Guid.NewGuid(),
            new RedeemPointsRequest(40, null)));

        Invalid(validator, new RedeemPointsCommand(Guid.Empty,
            new RedeemPointsRequest(40, null)),
            "LoyaltyAccountId");
        Invalid(validator, new RedeemPointsCommand(Guid.NewGuid(),
            new RedeemPointsRequest(0, null)),
            "Request.Points");
        Invalid(validator, new RedeemPointsCommand(Guid.NewGuid(),
            new RedeemPointsRequest(40, Guid.Empty)),
            "Request.SaleId");
    }

    [Fact]
    public void AdjustPoints_Valid_And_Invalid()
    {
        var validator = new AdjustPointsCommandValidator();
        Valid(validator, new AdjustPointsCommand(Guid.NewGuid(),
            new AdjustPointsRequest(25, null)));

        Invalid(validator, new AdjustPointsCommand(Guid.Empty,
            new AdjustPointsRequest(25, null)),
            "LoyaltyAccountId");
        Invalid(validator, new AdjustPointsCommand(Guid.NewGuid(),
            new AdjustPointsRequest(0, null)),
            "Request.PointsDelta");
        Invalid(validator, new AdjustPointsCommand(Guid.NewGuid(),
            new AdjustPointsRequest(25, Guid.Empty)),
            "Request.SaleId");
    }

    [Fact]
    public void ExpirePoints_Valid_And_Invalid()
    {
        var validator = new ExpirePointsCommandValidator();
        Valid(validator, new ExpirePointsCommand(Guid.NewGuid(),
            new ExpirePointsRequest(30, null)));

        Invalid(validator, new ExpirePointsCommand(Guid.Empty,
            new ExpirePointsRequest(30, null)),
            "LoyaltyAccountId");
        Invalid(validator, new ExpirePointsCommand(Guid.NewGuid(),
            new ExpirePointsRequest(0, null)),
            "Request.Points");
        Invalid(validator, new ExpirePointsCommand(Guid.NewGuid(),
            new ExpirePointsRequest(30, Guid.Empty)),
            "Request.SaleId");
    }

    // ------------------------------------------------------------------
    // Loyalty tier commands.
    // ------------------------------------------------------------------

    [Fact]
    public void CreateLoyaltyTier_Valid_And_Invalid()
    {
        var validator = new CreateLoyaltyTierCommandValidator();
        Valid(validator, new CreateLoyaltyTierCommand(
            new CreateLoyaltyTierRequest("SILVER", 100, 1.5m)));

        Invalid(validator, new CreateLoyaltyTierCommand(
            new CreateLoyaltyTierRequest("", 100, 1.5m)),
            "Request.Name");
        Invalid(validator, new CreateLoyaltyTierCommand(
            new CreateLoyaltyTierRequest(new string('N', 65), 100, 1.5m)),
            "Request.Name");
        Invalid(validator, new CreateLoyaltyTierCommand(
            new CreateLoyaltyTierRequest("SILVER", -1, 1.5m)),
            "Request.MinPoints");
        Invalid(validator, new CreateLoyaltyTierCommand(
            new CreateLoyaltyTierRequest("SILVER", 100, 0m)),
            "Request.Multiplier");
        Invalid(validator, new CreateLoyaltyTierCommand(
            new CreateLoyaltyTierRequest("SILVER", 100, 10m)),
            "Request.Multiplier");
    }

    [Fact]
    public void UpdateLoyaltyTier_Valid_And_Invalid()
    {
        var validator = new UpdateLoyaltyTierCommandValidator();
        Valid(validator, new UpdateLoyaltyTierCommand(Guid.NewGuid(),
            new UpdateLoyaltyTierRequest("GOLD", 500, 2.0m)));

        Invalid(validator, new UpdateLoyaltyTierCommand(Guid.Empty,
            new UpdateLoyaltyTierRequest("GOLD", 500, 2.0m)),
            "LoyaltyTierId");
        Invalid(validator, new UpdateLoyaltyTierCommand(Guid.NewGuid(),
            new UpdateLoyaltyTierRequest("", 500, 2.0m)),
            "Request.Name");
        Invalid(validator, new UpdateLoyaltyTierCommand(Guid.NewGuid(),
            new UpdateLoyaltyTierRequest("GOLD", -1, 2.0m)),
            "Request.MinPoints");
        Invalid(validator, new UpdateLoyaltyTierCommand(Guid.NewGuid(),
            new UpdateLoyaltyTierRequest("GOLD", 500, 0m)),
            "Request.Multiplier");
    }

    [Fact]
    public void DeleteLoyaltyTier_Valid_And_Invalid()
    {
        var validator = new DeleteLoyaltyTierCommandValidator();
        Valid(validator, new DeleteLoyaltyTierCommand(Guid.NewGuid()));

        Invalid(validator, new DeleteLoyaltyTierCommand(Guid.Empty), "LoyaltyTierId");
    }

    // ------------------------------------------------------------------
    // Queries.
    // ------------------------------------------------------------------

    [Fact]
    public void GetCustomerById_Valid_And_Invalid()
    {
        var validator = new GetCustomerByIdQueryValidator();
        Valid(validator, new GetCustomerByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetCustomerByIdQuery(Guid.Empty), "CustomerId");
    }

    [Fact]
    public void ListCustomers_Valid_And_Invalid()
    {
        var validator = new ListCustomersQueryValidator();
        Valid(validator, new ListCustomersQuery(new PaginationParams(1, 20), null, null));
        Valid(validator, new ListCustomersQuery(new PaginationParams(1, 20),
            Domain.Customer.Active, "CUST"));

        Invalid(validator, new ListCustomersQuery(new PaginationParams(0, 20), null, null),
            "Paging.Page");
        Invalid(validator, new ListCustomersQuery(new PaginationParams(1, 0), null, null),
            "Paging.PageSize");
        Invalid(validator, new ListCustomersQuery(new PaginationParams(1, 101), null, null),
            "Paging.PageSize");
        Invalid(validator, new ListCustomersQuery(new PaginationParams(1, 20), "DELETED", null),
            "Status");
        Invalid(validator, new ListCustomersQuery(new PaginationParams(1, 20), null,
            new string('S', 201)),
            "Search");
    }

    [Fact]
    public void GetCustomerAddressById_Valid_And_Invalid()
    {
        var validator = new GetCustomerAddressByIdQueryValidator();
        Valid(validator, new GetCustomerAddressByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetCustomerAddressByIdQuery(Guid.Empty), "CustomerAddressId");
    }

    [Fact]
    public void ListCustomerAddresses_Valid_And_Invalid()
    {
        var validator = new ListCustomerAddressesQueryValidator();
        Valid(validator, new ListCustomerAddressesQuery(new PaginationParams(1, 20),
            Guid.NewGuid(), null));
        Valid(validator, new ListCustomerAddressesQuery(new PaginationParams(1, 20),
            Guid.NewGuid(), CustomerAddress.Work));

        Invalid(validator, new ListCustomerAddressesQuery(new PaginationParams(0, 20),
            Guid.NewGuid(), null),
            "Paging.Page");
        Invalid(validator, new ListCustomerAddressesQuery(new PaginationParams(1, 101),
            Guid.NewGuid(), null),
            "Paging.PageSize");
        Invalid(validator, new ListCustomerAddressesQuery(new PaginationParams(1, 20),
            Guid.Empty, null),
            "CustomerId");
        Invalid(validator, new ListCustomerAddressesQuery(new PaginationParams(1, 20),
            Guid.NewGuid(), "POSTAL"),
            "AddressType");
    }

    [Fact]
    public void GetLoyaltyAccountById_Valid_And_Invalid()
    {
        var validator = new GetLoyaltyAccountByIdQueryValidator();
        Valid(validator, new GetLoyaltyAccountByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetLoyaltyAccountByIdQuery(Guid.Empty), "LoyaltyAccountId");
    }

    [Fact]
    public void GetLoyaltyAccountByCustomer_Valid_And_Invalid()
    {
        var validator = new GetLoyaltyAccountByCustomerQueryValidator();
        Valid(validator, new GetLoyaltyAccountByCustomerQuery(Guid.NewGuid()));

        Invalid(validator, new GetLoyaltyAccountByCustomerQuery(Guid.Empty), "CustomerId");
    }

    [Fact]
    public void ListLoyaltyTransactions_Valid_And_Invalid()
    {
        var validator = new ListLoyaltyTransactionsQueryValidator();
        Valid(validator, new ListLoyaltyTransactionsQuery(new PaginationParams(1, 20),
            Guid.NewGuid(), null, null));
        Valid(validator, new ListLoyaltyTransactionsQuery(new PaginationParams(1, 20),
            Guid.NewGuid(), LoyaltyTransaction.Earn, Guid.NewGuid()));

        Invalid(validator, new ListLoyaltyTransactionsQuery(new PaginationParams(0, 20),
            Guid.NewGuid(), null, null),
            "Paging.Page");
        Invalid(validator, new ListLoyaltyTransactionsQuery(new PaginationParams(1, 101),
            Guid.NewGuid(), null, null),
            "Paging.PageSize");
        Invalid(validator, new ListLoyaltyTransactionsQuery(new PaginationParams(1, 20),
            Guid.Empty, null, null),
            "LoyaltyAccountId");
        Invalid(validator, new ListLoyaltyTransactionsQuery(new PaginationParams(1, 20),
            Guid.NewGuid(), "EXPIRE", null),
            "TxnType");
        Invalid(validator, new ListLoyaltyTransactionsQuery(new PaginationParams(1, 20),
            Guid.NewGuid(), null, Guid.Empty),
            "SaleId");
    }

    [Fact]
    public void GetLoyaltyTierById_Valid_And_Invalid()
    {
        var validator = new GetLoyaltyTierByIdQueryValidator();
        Valid(validator, new GetLoyaltyTierByIdQuery(Guid.NewGuid()));

        Invalid(validator, new GetLoyaltyTierByIdQuery(Guid.Empty), "LoyaltyTierId");
    }

    [Fact]
    public void ListLoyaltyTiers_Valid_And_Invalid()
    {
        var validator = new ListLoyaltyTiersQueryValidator();
        Valid(validator, new ListLoyaltyTiersQuery(new PaginationParams(1, 20)));

        Invalid(validator, new ListLoyaltyTiersQuery(new PaginationParams(0, 20)),
            "Paging.Page");
        Invalid(validator, new ListLoyaltyTiersQuery(new PaginationParams(1, 101)),
            "Paging.PageSize");
    }
}
