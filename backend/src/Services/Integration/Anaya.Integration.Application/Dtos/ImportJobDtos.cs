using Anaya.Integration.Domain;

namespace Anaya.Integration.Application;

public sealed record CreateImportJobRequest(string Source, string EntityType,
    int TotalRows);

public sealed record UpdateImportJobProgressRequest(int ProcessedRows,
    int FailedRows, int? TotalRows);

public sealed record ImportJobResponse(Guid Id, string Source, string EntityType,
    string Status, int TotalRows, int ProcessedRows, int FailedRows,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ImportJobResponse From(ImportJob j) => new(j.Id, j.Source,
        j.EntityType, j.Status, j.TotalRows, j.ProcessedRows, j.FailedRows,
        j.CreatedAt, j.UpdatedAt, j.Version);
}
