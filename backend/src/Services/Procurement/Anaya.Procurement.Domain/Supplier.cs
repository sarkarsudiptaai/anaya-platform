using Anaya.Shared.Kernel;

namespace Anaya.Procurement.Domain;

/// <summary>One supplier a store can buy from. Only Anaya Wholesale is named in the sources so far.</summary>
public sealed class Supplier : IAuditable
{
    public const string Active = "ACTIVE";
    public const string Inactive = "INACTIVE";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Gstin { get; private set; }
    /// <summary>Contact details as raw JSON (maps to the jsonb column); shape is not fixed by any source.</summary>
    public string? ContactJson { get; private set; }
    public string? PaymentTerms { get; private set; }
    public string Status { get; private set; } = Active;
    // Slice 12 supplier terms (S-E10.14).
    public int? LeadTimeDays { get; private set; }
    public decimal? Moq { get; private set; }
    public decimal? Rating { get; private set; }
    public int? PaymentTermsDays { get; private set; }
    public Result SetTerms(int? leadTimeDays, decimal? moq, decimal? rating,
        int? paymentTermsDays)
    {
        if (leadTimeDays is < 0 || moq is < 0 || paymentTermsDays is < 0)
            return Result.Failure(Errors.Validation("Terms cannot be negative."));
        if (rating is < 0 or > 5)
            return Result.Failure(Errors.Validation("Rating must be between 0 and 5."));
        LeadTimeDays = leadTimeDays; Moq = moq; Rating = rating;
        PaymentTermsDays = paymentTermsDays;
        return Result.Success();
    }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private Supplier()
    {
    }

    private Supplier(string code, string name, string? gstin, string? contactJson, string? paymentTerms)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        Gstin = gstin;
        ContactJson = contactJson;
        PaymentTerms = paymentTerms;
    }

    public static Result<Supplier> Create(string code, string name, string? gstin,
        string? contactJson, string? paymentTerms)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<Supplier>.Failure(Errors.Validation("Supplier code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<Supplier>.Failure(Errors.Validation("Supplier name is required."));
        }

        return Result<Supplier>.Success(new Supplier(code.Trim(), name.Trim(),
            BlankToNull(gstin), BlankToNull(contactJson), BlankToNull(paymentTerms)));
    }

    public Result Update(string name, string? gstin, string? contactJson, string? paymentTerms)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Supplier name is required."));
        }

        Name = name.Trim();
        Gstin = BlankToNull(gstin);
        ContactJson = BlankToNull(contactJson);
        PaymentTerms = BlankToNull(paymentTerms);
        return Result.Success();
    }

    /// <summary>Deactivation is a state change, not a delete: purchase orders keep pointing at the supplier.</summary>
    public void Deactivate()
    {
        Status = Inactive;
    }

    private static string? BlankToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
