using Anaya.Shared.Kernel;

namespace Anaya.Identity.Domain;

/// <summary>A person who can sign in to the platform.</summary>
public sealed class User : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";
    public const string Invited = "INVITED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Email { get; private set; } = string.Empty;
    public string? FullName { get; private set; }
    public string? Phone { get; private set; }
    public string Status { get; private set; } = Active;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private User()
    {
    }

    private User(Guid tenantId, string email, string? fullName, string? phone, string status)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        Email = email;
        FullName = fullName;
        Phone = phone;
        Status = status;
    }

    public static Result<User> Create(Guid tenantId, string email, string? fullName, string? phone, string status = Active)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<User>.Failure(Errors.Validation("TenantId is required."));
        }

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
        {
            return Result<User>.Failure(Errors.Validation("A valid email is required."));
        }

        var normalized = NormalizeStatus(status);
        if (normalized is null)
        {
            return Result<User>.Failure(Errors.Validation("Status must be ACTIVE, INACTIVE or INVITED."));
        }

        return Result<User>.Success(new User(tenantId, email.Trim(), BlankToNull(fullName),
            BlankToNull(phone), normalized));
    }

    public Result Update(string? fullName, string? phone)
    {
        FullName = BlankToNull(fullName);
        Phone = BlankToNull(phone);
        return Result.Success();
    }

    /// <summary>Deactivation is a state change, not a delete: audit rows and tokens keep pointing at the user.</summary>
    public void Deactivate()
    {
        Status = Inactive;
    }

    public void Activate()
    {
        Status = Active;
    }

    private static string? NormalizeStatus(string value)
    {
        var upper = value.Trim().ToUpperInvariant();
        return upper is Active or Inactive or Invited ? upper : null;
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
