using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Commands.GstLedgerEntries;

/// <summary>
/// Records the GST amounts (CGST/SGST/IGST and ITC claimed) for one
/// document, for one period. Append-only — a recorded entry is never
/// edited or deleted; a correction is a new entry. This ledger records
/// tax amounts per the DDL; it does not re-post Finance entries. Emits
/// <c>GstLedgerEntryRecorded</c>.
/// </summary>
public sealed record CreateGstLedgerEntryCommand(CreateGstLedgerEntryRequest Request)
    : ICommand<GstLedgerEntryResponse>;

public sealed class CreateGstLedgerEntryCommandValidator
    : AbstractValidator<CreateGstLedgerEntryCommand>
{
    public CreateGstLedgerEntryCommandValidator()
    {
        RuleFor(x => x.Request.DocumentId).NotEmpty();
        RuleFor(x => x.Request.DocumentType).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Cgst).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.Sgst).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.Igst).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.ItcClaimed).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.Period).NotEmpty().MaximumLength(32);
    }
}

public sealed class CreateGstLedgerEntryCommandHandler
    : IRequestHandler<CreateGstLedgerEntryCommand, Result<GstLedgerEntryResponse>>
{
    private readonly IGstLedgerEntryRepository _entries;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateGstLedgerEntryCommandHandler(IGstLedgerEntryRepository entries,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _entries = entries;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<GstLedgerEntryResponse>> Handle(
        CreateGstLedgerEntryCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;
        // Slice 12 (S-E10.6): real documents auto-post from their tax
        // snapshot via consumers; a caller-stated CGST/SGST/IGST split for
        // them is no longer accepted. Manual entries are adjustments only.
        if (request.DocumentType.Trim().ToUpperInvariant() is
            "POS_SALE" or "ORDER_INVOICE" or "SUPPLIER_INVOICE" or "RETURN_REFUND")
        {
            return Result<GstLedgerEntryResponse>.Failure(Errors.Validation(
                $"{request.DocumentType} auto-posts from the document tax snapshot; " +
                "caller-stated tax splits are not accepted. Use MANUAL_ADJUSTMENT " +
                "for a genuine correction."));
        }

        var created = Domain.GstLedgerEntry.Create(request.DocumentId,
            request.DocumentType, request.Cgst, request.Sgst, request.Igst,
            request.ItcClaimed, request.Period);
        if (created.IsFailure)
        {
            return Result<GstLedgerEntryResponse>.Failure(created.Error!);
        }

        var entry = created.Value!;
        _entries.Add(entry);

        await _outbox.AddAsync("GstLedgerEntry", entry.Id,
            nameof(GstLedgerEntryRecorded),
            new GstLedgerEntryRecorded(_tenant.TenantId, entry.Id, entry.DocumentType,
                entry.DocumentId, entry.Cgst, entry.Sgst, entry.Igst,
                entry.ItcClaimed, entry.Period, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<GstLedgerEntryResponse>.Success(GstLedgerEntryResponse.From(entry));
    }
}
