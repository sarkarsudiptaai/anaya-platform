using Anaya.Shared.Kernel;

namespace Anaya.Integration.Domain;

/// <summary>
/// A bulk export job (masters or reports to a file). This service TRACKS
/// the job — it does not write the file; the file movement itself is a
/// future vendor implementation. Lifecycle: PENDING → RUNNING →
/// COMPLETED, or PENDING/RUNNING → FAILED. Completing records where the
/// file ended up; a completed export without a file location is
/// meaningless, so FileLocation is required on completion. A job is
/// history once created — it is never edited outside its lifecycle and
/// never deleted.
/// </summary>
public sealed class ExportJob : IAuditable
{
    public const string Pending = "PENDING";
    public const string Running = "RUNNING";
    public const string Completed = "COMPLETED";
    public const string Failed = "FAILED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string EntityType { get; private set; } = string.Empty;
    public string Status { get; private set; } = Pending;
    public string? FileLocation { get; private set; }
    // Slice 14 S-E15.3 export pipeline / scheduling fields.
    public string Format { get; private set; } = "CSV";
    public string? ContentHash { get; private set; }
    public string? ScheduleCron { get; private set; }
    public DateTimeOffset? NextRunAt { get; private set; }
    public int RowCount { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ExportJob()
    {
    }

    private ExportJob(string entityType)
    {
        Id = Guid.NewGuid();
        EntityType = entityType;
    }

    public static Result<ExportJob> Create(string entityType)
    {
        if (string.IsNullOrWhiteSpace(entityType))
        {
            return Result<ExportJob>.Failure(Errors.Validation(
                "EntityType is required."));
        }

        return Result<ExportJob>.Success(new ExportJob(entityType.Trim()));
    }

    public Result Start()
    {
        if (Status != Pending)
        {
            return Result.Failure(Errors.Validation(
                "Only a PENDING job can be started."));
        }

        Status = Running;
        return Result.Success();
    }

    public Result Complete(string fileLocation)
    {
        if (Status != Running)
        {
            return Result.Failure(Errors.Validation(
                "Only a RUNNING job can be completed."));
        }

        if (string.IsNullOrWhiteSpace(fileLocation))
        {
            return Result.Failure(Errors.Validation(
                "FileLocation is required when completing an export."));
        }

        Status = Completed;
        FileLocation = fileLocation.Trim();
        return Result.Success();
    }

    public Result Fail()
    {
        if (Status is not Pending and not Running)
        {
            return Result.Failure(Errors.Validation(
                "Only a PENDING or RUNNING job can fail."));
        }

        Status = Failed;
        return Result.Success();
    }

    /// <summary>Slice 14: generated export receipt (content itself is
    /// returned to the caller / stored by the file seam, hash kept here).</summary>
    public Result RecordGenerated(string format, int rowCount, string contentHash,
        string fileLocation, string? scheduleCron, DateTimeOffset? nextRunAt)
    {
        var fmt = (format ?? "CSV").Trim().ToUpperInvariant();
        if (fmt is not ("CSV" or "JSON"))
            return Result.Failure(Errors.Validation("Format must be CSV or JSON."));
        Format = fmt; RowCount = rowCount; ContentHash = contentHash;
        FileLocation = fileLocation; ScheduleCron = scheduleCron;
        NextRunAt = nextRunAt; Status = Completed;
        return Result.Success();
    }

    /// <summary>Daily/weekly schedule shorthand → next run (cron stored verbatim).</summary>
    public static DateTimeOffset? NextRunFor(string? schedule, DateTimeOffset now)
        => (schedule ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "DAILY" => now.AddDays(1),
            "WEEKLY" => now.AddDays(7),
            "HOURLY" => now.AddHours(1),
            _ => null,
        };
}
