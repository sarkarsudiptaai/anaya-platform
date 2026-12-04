using Anaya.Production.Domain;

namespace Anaya.Production.Application;

public sealed record SubcontractorResponse(Guid Id, Guid SupplierId, string? Capability,
    string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, int Version)
{
    public static SubcontractorResponse From(Subcontractor s) =>
        new(s.Id, s.SupplierId, s.Capability, s.Status, s.CreatedAt, s.UpdatedAt, s.Version);
}

public sealed record CreateSubcontractorRequest(Guid SupplierId, string? Capability);
