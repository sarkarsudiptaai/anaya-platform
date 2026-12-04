using Anaya.Shared.Kernel;

namespace Anaya.Production.Domain;

/// <summary>
/// A work centre where manufacturing happens, with daily capacity and a working
/// calendar. No table references work centres yet (work orders do not carry a
/// work-centre id in sql/05_production.sql), so a work centre can be deleted
/// freely — capacity planning against work centres is a later step.
/// </summary>
public sealed class WorkCentre : IAuditable
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public decimal? CapacityPerDay { get; private set; }
    /// <summary>Working calendar as JSON (jsonb in the database).</summary>
    public string? CalendarJson { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private WorkCentre()
    {
    }

    private WorkCentre(string code, string name, decimal? capacityPerDay, string? calendarJson)
    {
        Id = Guid.NewGuid();
        Code = code;
        Name = name;
        CapacityPerDay = capacityPerDay;
        CalendarJson = calendarJson;
    }

    public static Result<WorkCentre> Create(string code, string name,
        decimal? capacityPerDay, string? calendarJson)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result<WorkCentre>.Failure(Errors.Validation("Code is required."));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return Result<WorkCentre>.Failure(Errors.Validation("Name is required."));
        }

        if (capacityPerDay.HasValue && capacityPerDay.Value < 0)
        {
            return Result<WorkCentre>.Failure(Errors.Validation("CapacityPerDay cannot be negative."));
        }

        return Result<WorkCentre>.Success(new WorkCentre(code.Trim(), name.Trim(),
            capacityPerDay, string.IsNullOrWhiteSpace(calendarJson) ? null : calendarJson.Trim()));
    }

    public Result Update(string name, decimal? capacityPerDay, string? calendarJson)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure(Errors.Validation("Name is required."));
        }

        if (capacityPerDay.HasValue && capacityPerDay.Value < 0)
        {
            return Result.Failure(Errors.Validation("CapacityPerDay cannot be negative."));
        }

        Name = name.Trim();
        CapacityPerDay = capacityPerDay;
        CalendarJson = string.IsNullOrWhiteSpace(calendarJson) ? null : calendarJson.Trim();
        return Result.Success();
    }
}
