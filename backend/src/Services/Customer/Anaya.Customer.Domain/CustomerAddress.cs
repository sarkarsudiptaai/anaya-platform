using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// One saved address for a customer. <c>Address</c> is the raw JSON document
/// stored in the jsonb column — the Domain layer never parses JSON (blueprint
/// section 2), so this entity only requires it to be non-empty; the shape of
/// the document is the caller's contract. One address per customer is the
/// default; the handler clears the other defaults when one is set.
/// </summary>
public sealed class CustomerAddress : IAuditable
{
    public const string Home = "HOME";
    public const string Work = "WORK";
    public const string Other = "OTHER";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; private set; }
    public string AddressType { get; private set; } = string.Empty;
    public string Address { get; private set; } = string.Empty;
    public bool IsDefault { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private CustomerAddress()
    {
    }

    private CustomerAddress(Guid customerId, string addressType, string address,
        bool isDefault)
    {
        Id = Guid.NewGuid();
        CustomerId = customerId;
        AddressType = addressType;
        Address = address;
        IsDefault = isDefault;
    }

    public static Result<CustomerAddress> Create(Guid customerId, string addressType,
        string address, bool isDefault)
    {
        if (customerId == Guid.Empty)
        {
            return Result<CustomerAddress>.Failure(Errors.Validation("CustomerId is required."));
        }

        if (addressType is not (Home or Work or Other))
        {
            return Result<CustomerAddress>.Failure(Errors.Validation(
                "AddressType must be HOME, WORK or OTHER."));
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            return Result<CustomerAddress>.Failure(Errors.Validation("Address is required."));
        }

        return Result<CustomerAddress>.Success(new CustomerAddress(customerId,
            addressType, address.Trim(), isDefault));
    }

    /// <summary>Full replace of the editable fields (PUT semantics).</summary>
    public Result Update(string addressType, string address, bool isDefault)
    {
        if (addressType is not (Home or Work or Other))
        {
            return Result.Failure(Errors.Validation(
                "AddressType must be HOME, WORK or OTHER."));
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            return Result.Failure(Errors.Validation("Address is required."));
        }

        AddressType = addressType;
        Address = address.Trim();
        IsDefault = isDefault;
        return Result.Success();
    }

    /// <summary>Merge (Slice 10): move this address to the survivor. The
    /// handler clears the default flag when the survivor already has one.</summary>
    public Result ReassignTo(Guid customerId, bool keepDefault)
    {
        if (customerId == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("CustomerId is required."));
        }

        CustomerId = customerId;
        if (!keepDefault)
        {
            IsDefault = false;
        }

        return Result.Success();
    }

    /// <summary>Sets or clears the default flag (the handler enforces one default).</summary>
    public Result SetDefault(bool isDefault)
    {
        IsDefault = isDefault;
        return Result.Success();
    }
}
