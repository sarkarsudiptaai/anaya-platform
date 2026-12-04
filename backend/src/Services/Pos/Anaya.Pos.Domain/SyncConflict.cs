using Anaya.Shared.Kernel;

namespace Anaya.Pos.Domain;

/// <summary>
/// Where local and server copies disagree, a person decides — the conflict
/// stays OPEN until resolved. Server wins for masters; the charged price on
/// a bill never changes. Resolution is recorded as free text (e.g.
/// "SERVER_WINS" or "LOCAL_WINS" with the reason) plus who decided it.
/// Payloads are JSON text, stored as strings like the kernel's OutboxEvent,
/// so the Domain stays free of JSON types.
/// </summary>
public sealed class SyncConflict : IAuditable
{
    public const string Open = "OPEN";
    public const string Resolved = "RESOLVED";

    public Guid Id { get; private set; }
    public Guid TenantId { get; set; }
    public string DocumentType { get; private set; } = string.Empty;
    public Guid DocumentId { get; private set; }
    public string? LocalPayload { get; private set; }
    public string? ServerPayload { get; private set; }
    public string Status { get; private set; } = Open;
    public Guid? ResolvedBy { get; private set; }
    public string? Resolution { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }

    // EF Core.
    private SyncConflict()
    {
    }

    private SyncConflict(string documentType, Guid documentId, string? localPayload,
        string? serverPayload)
    {
        Id = Guid.NewGuid();
        DocumentType = documentType;
        DocumentId = documentId;
        LocalPayload = localPayload;
        ServerPayload = serverPayload;
    }

    public static Result<SyncConflict> Create(string documentType, Guid documentId,
        string? localPayload, string? serverPayload)
    {
        if (string.IsNullOrWhiteSpace(documentType))
        {
            return Result<SyncConflict>.Failure(Errors.Validation(
                "DocumentType is required."));
        }

        if (documentId == Guid.Empty)
        {
            return Result<SyncConflict>.Failure(Errors.Validation(
                "DocumentId is required."));
        }

        return Result<SyncConflict>.Success(new SyncConflict(documentType.Trim(), documentId,
            string.IsNullOrWhiteSpace(localPayload) ? null : localPayload,
            string.IsNullOrWhiteSpace(serverPayload) ? null : serverPayload));
    }

    public Result Resolve(Guid resolvedBy, string resolution)
    {
        if (Status != Open)
        {
            return Result.Failure(Errors.Validation(
                $"Only an OPEN conflict can be resolved (current status: {Status})."));
        }

        if (resolvedBy == Guid.Empty)
        {
            return Result.Failure(Errors.Validation("ResolvedBy is required."));
        }

        if (string.IsNullOrWhiteSpace(resolution))
        {
            return Result.Failure(Errors.Validation("Resolution is required."));
        }

        ResolvedBy = resolvedBy;
        Resolution = resolution.Trim();
        Status = Resolved;
        return Result.Success();
    }
}
