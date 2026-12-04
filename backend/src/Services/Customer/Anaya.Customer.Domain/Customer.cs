using Anaya.Shared.Kernel;

namespace Anaya.Customer.Domain;

/// <summary>
/// One retail (B2C) customer. The customer master is structure only until
/// Phase 5 (M01 Option B): D-3, the customer identity key, is formally
/// deferred, so <see cref="IdentityKeyType"/> defaults to PHONE for now and
/// the SQL carries no CHECK on it — this entity does not invent an
/// identity-key scheme. Code is unique per tenant. Status ACTIVE/INACTIVE
/// only; there is no delete in the usual sense — a customer is deactivated,
/// and Delete is guarded in the handler (a customer with a loyalty account
/// or addresses cannot be deleted, because the DDL FKs would reject it).
/// </summary>
public sealed class Customer : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";

    /// <summary>The identity key in use until the Phase 5 decision (D-3).</summary>
    public const string IdentityKeyPhone = "PHONE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    /// <summary>TO CONFIRM at the Phase 5 freeze (M01): customer names.</summary>
    public string FullName { get; private set; } = string.Empty;
    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string IdentityKeyType { get; private set; } = IdentityKeyPhone;
    public string Status { get; private set; } = Active;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Customer()
    {
    }

    private Customer(string code, string fullName, string? phone, string? email,
        string identityKeyType)
    {
        Id = Guid.NewGuid();
        Code = code;
        FullName = fullName;
        Phone = phone;
        Email = email;
        IdentityKeyType = identityKeyType;
    }

    public static Result<Customer> Create(string code, string fullName, string? phone,
        string? email, string? identityKeyType)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Customer>.Failure(Errors.Validation("Code is required."));
        }

        if (string.IsNullOrWhiteSpace(fullName))
        {
            return Result<Customer>.Failure(Errors.Validation("FullName is required."));
        }

        if (phone is not null && string.IsNullOrWhiteSpace(phone))
        {
            return Result<Customer>.Failure(Errors.Validation(
                "Phone must not be blank when given."));
        }

        if (email is not null && string.IsNullOrWhiteSpace(email))
        {
            return Result<Customer>.Failure(Errors.Validation(
                "Email must not be blank when given."));
        }

        // D-3 is deferred: the only value the DDL names is PHONE, and there
        // is no CHECK on the column, so any non-empty value is accepted and
        // a missing one defaults to PHONE.
        var keyType = string.IsNullOrWhiteSpace(identityKeyType)
            ? IdentityKeyPhone
            : identityKeyType.Trim();

        return Result<Customer>.Success(new Customer(code.Trim(), fullName.Trim(),
            phone?.Trim(), email?.Trim(), keyType));
    }

    /// <summary>Full replace of the editable fields (PUT semantics).</summary>
    public Result Update(string fullName, string? phone, string? email,
        string? identityKeyType)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return Result.Failure(Errors.Validation("FullName is required."));
        }

        if (phone is not null && string.IsNullOrWhiteSpace(phone))
        {
            return Result.Failure(Errors.Validation(
                "Phone must not be blank when given."));
        }

        if (email is not null && string.IsNullOrWhiteSpace(email))
        {
            return Result.Failure(Errors.Validation(
                "Email must not be blank when given."));
        }

        FullName = fullName.Trim();
        Phone = phone?.Trim();
        Email = email?.Trim();
        IdentityKeyType = string.IsNullOrWhiteSpace(identityKeyType)
            ? IdentityKeyPhone
            : identityKeyType.Trim();
        return Result.Success();
    }

    public Result Activate()
    {
        if (Status == Active)
        {
            return Result.Failure(Errors.Validation("Customer is already ACTIVE."));
        }

        Status = Active;
        return Result.Success();
    }

    public Result Deactivate()
    {
        if (Status == Inactive)
        {
            return Result.Failure(Errors.Validation("Customer is already INACTIVE."));
        }

        Status = Inactive;
        return Result.Success();
    }
}
