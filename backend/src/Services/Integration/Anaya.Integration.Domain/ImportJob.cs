using Anaya.Shared.Kernel;

namespace Anaya.Integration.Domain;

/// <summary>
/// A bulk import job (masters or transactions from a file). This service
/// TRACKS the job — it does not move the file or apply its rows; the file
/// movement itself is a future vendor implementation. Lifecycle: PENDING →
/// RUNNING → COMPLETED, or PENDING/RUNNING → FAILED. Progress is recorded
/// while RUNNING: processed plus failed rows can never exceed the total
/// once a total is known (a total of 0 means "not yet known"). A job is
/// history once created — it is never edited outside its lifecycle and
/// never deleted.
/// </summary>
public sealed class ImportJob : IAuditable
{
    public const string Pending = "PENDING";
    public const string Running = "RUNNING";
    public const string Completed = "COMPLETED";
    public const string Failed = "FAILED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string Source { get; private set; } = string.Empty;
    public string EntityType { get; private set; } = string.Empty;
    public string Status { get; private set; } = Pending;
    public int TotalRows { get; private set; }
    public int ProcessedRows { get; private set; }
    public int FailedRows { get; private set; }
    // Slice 14 S-E15.3 pipeline fields.
    public string? MappingJson { get; private set; }
    public string CommitPolicy { get; private set; } = "COMMIT_VALID";
    public bool DryRun { get; private set; }
    public string? ValidationReportJson { get; private set; }
    public int CommittedRows { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private ImportJob()
    {
    }

    private ImportJob(string source, string entityType, int totalRows)
    {
        Id = Guid.NewGuid();
        Source = source;
        EntityType = entityType;
        TotalRows = totalRows;
    }

    public static Result<ImportJob> Create(string source, string entityType,
        int totalRows)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return Result<ImportJob>.Failure(Errors.Validation(
                "Source is required."));
        }

        if (string.IsNullOrWhiteSpace(entityType))
        {
            return Result<ImportJob>.Failure(Errors.Validation(
                "EntityType is required."));
        }

        if (totalRows < 0)
        {
            return Result<ImportJob>.Failure(Errors.Validation(
                "TotalRows cannot be negative."));
        }

        return Result<ImportJob>.Success(new ImportJob(
            source.Trim(), entityType.Trim(), totalRows));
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

    /// <summary>
    /// Records progress while RUNNING. The total may be supplied once it
    /// is known (a job created with 0 rows); it can never shrink below
    /// the rows already accounted for.
    /// </summary>
    public Result UpdateProgress(int processedRows, int failedRows,
        int? totalRows)
    {
        if (Status != Running)
        {
            return Result.Failure(Errors.Validation(
                "Only a RUNNING job can record progress."));
        }

        if (processedRows < 0 || failedRows < 0)
        {
            return Result.Failure(Errors.Validation(
                "ProcessedRows and FailedRows cannot be negative."));
        }

        var effectiveTotal = totalRows ?? TotalRows;
        if (effectiveTotal < 0)
        {
            return Result.Failure(Errors.Validation(
                "TotalRows cannot be negative."));
        }

        if (effectiveTotal > 0 && processedRows + failedRows > effectiveTotal)
        {
            return Result.Failure(Errors.Validation(
                "ProcessedRows plus FailedRows cannot exceed TotalRows."));
        }

        if (totalRows is not null && totalRows.Value < ProcessedRows + FailedRows)
        {
            return Result.Failure(Errors.Validation(
                "TotalRows cannot be below the rows already accounted for."));
        }

        TotalRows = effectiveTotal;
        ProcessedRows = processedRows;
        FailedRows = failedRows;
        return Result.Success();
    }

    public Result Complete()
    {
        if (Status != Running)
        {
            return Result.Failure(Errors.Validation(
                "Only a RUNNING job can be completed."));
        }

        Status = Completed;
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

    /// <summary>Slice 14: pipeline configuration + validation outcome.</summary>
    public Result ConfigurePipeline(string? mappingJson, string commitPolicy, bool dryRun)
    {
        var policy = (commitPolicy ?? "COMMIT_VALID").Trim().ToUpperInvariant();
        if (policy is not ("COMMIT_VALID" or "ALL_OR_NOTHING"))
            return Result.Failure(Errors.Validation(
                "CommitPolicy must be COMMIT_VALID or ALL_OR_NOTHING."));
        MappingJson = mappingJson; CommitPolicy = policy; DryRun = dryRun;
        return Result.Success();
    }

    public Result RecordValidation(int total, int valid, int invalid,
        int committed, string reportJson)
    {
        if (Status is Completed or Failed)
            return Result.Failure(Errors.Validation("Job is already finished."));
        TotalRows = total; ProcessedRows = valid; FailedRows = invalid;
        CommittedRows = committed; ValidationReportJson = reportJson;
        Status = DryRun ? Completed : (invalid > 0 && CommitPolicy == "ALL_OR_NOTHING" && committed == 0 ? Failed : Completed);
        return Result.Success();
    }
}
