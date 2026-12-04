using Anaya.Integration.Domain;

namespace Anaya.Integration.Application;

public sealed record CreateExportJobRequest(string EntityType);

public sealed record CompleteExportJobRequest(string FileLocation);

public sealed record ExportJobResponse(Guid Id, string EntityType, string Status,
    string? FileLocation,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static ExportJobResponse From(ExportJob j) => new(j.Id, j.EntityType,
        j.Status, j.FileLocation, j.CreatedAt, j.UpdatedAt, j.Version);
}
