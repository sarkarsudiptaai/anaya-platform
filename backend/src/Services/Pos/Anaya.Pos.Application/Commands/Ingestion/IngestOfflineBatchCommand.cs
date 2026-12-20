using System.Text.Json;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Commands.Devices;
using Anaya.Pos.Application.Repositories;
using Anaya.Pos.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Pos.Application.Commands.Ingestion;

/// <summary>
/// Offline ingestion protocol (Slice 5, S-E4.2/S-E4.3): an enrolled device
/// uploads a batch of documents captured offline; each document is one
/// atomic ingestion unit (sale + lines + payments + ingestion ledger +
/// conflicts + outbox commit together, per document) and gets its own
/// ack/reject with reasons. Rules executed by the system, not free text:
/// masters server-wins, the charged price stands (variance → typed
/// conflict + exception case), a late sale lands on its business date
/// without rewriting a closed day/Z, oversell risk → conflict, duplicate
/// replay returns the original server identity and never double-posts.
/// Authentication is the device credential (bound to store+till); a JWT
/// actor, when present, is recorded as the cashier.
/// </summary>
public sealed record IngestOfflineBatchCommand(Guid DeviceId, string? Credential,
    IngestBatchRequest Request, PosActor? Actor = null)
    : ICommand<IngestBatchResponse>;

public sealed class IngestOfflineBatchCommandValidator
    : AbstractValidator<IngestOfflineBatchCommand>
{
    public IngestOfflineBatchCommandValidator()
    {
        RuleFor(x => x.DeviceId).NotEmpty();
        RuleFor(x => x.Request.Documents).NotEmpty()
            .Must(d => d.Count <= 100)
            .WithMessage("A batch carries at most 100 documents.");
    }
}

public sealed class IngestOfflineBatchCommandHandler
    : IRequestHandler<IngestOfflineBatchCommand, Result<IngestBatchResponse>>
{
    private readonly IDeviceRepository _devices;
    private readonly IOfflineIngestionRepository _ingestions;
    private readonly ISaleRepository _sales;
    private readonly ISaleLineRepository _lines;
    private readonly ISalePaymentRepository _payments;
    private readonly IDaySessionRepository _sessions;
    private readonly ISyncConflictRepository _conflicts;
    private readonly IStoreAssortmentRepository? _assortment;
    private readonly IMasterPackRepository? _pack;
    private readonly IStorePriceListAssignmentRepository? _assignments;
    private readonly IPosAuditLogRepository? _audit;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;
    private readonly OfflinePolicyOptions _policy;
    private readonly BusinessDayOptions _businessDay;
    private readonly TimeProvider _clock;

    public IngestOfflineBatchCommandHandler(IDeviceRepository devices,
        IOfflineIngestionRepository ingestions, ISaleRepository sales,
        ISaleLineRepository lines, ISalePaymentRepository payments,
        IDaySessionRepository sessions, ISyncConflictRepository conflicts,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant,
        IStoreAssortmentRepository? assortment = null,
        IMasterPackRepository? pack = null,
        IStorePriceListAssignmentRepository? assignments = null,
        IPosAuditLogRepository? audit = null,
        OfflinePolicyOptions? policy = null,
        BusinessDayOptions? businessDay = null, TimeProvider? clock = null)
    {
        _devices = devices; _ingestions = ingestions; _sales = sales;
        _lines = lines; _payments = payments; _sessions = sessions;
        _conflicts = conflicts; _uow = uow; _outbox = outbox; _tenant = tenant;
        _assortment = assortment; _pack = pack; _assignments = assignments;
        _audit = audit; _policy = policy ?? new OfflinePolicyOptions();
        _businessDay = businessDay ?? new BusinessDayOptions();
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<Result<IngestBatchResponse>> Handle(
        IngestOfflineBatchCommand cmd, CancellationToken ct)
    {
        var auth = await DeviceGuard.AuthenticateAsync(_devices, cmd.DeviceId,
            cmd.Credential, ct);
        if (auth.IsFailure) return Result<IngestBatchResponse>.Failure(auth.Error!);
        var device = auth.Value!;
        var results = new List<IngestDocumentResult>();
        foreach (var document in cmd.Request.Documents
                     .OrderBy(d => d.DeviceSequence))
        {
            results.Add(await IngestOneAsync(device, document, cmd.Actor, ct));
        }
        var latest = _pack is null ? 0 : await _pack.LatestVersionAsync(ct);
        return Result<IngestBatchResponse>.Success(new IngestBatchResponse(
            device.Id, _clock.GetUtcNow(), latest, device.LastIngestedSequence,
            results));
    }

    private async Task<IngestDocumentResult> IngestOneAsync(EnrolledDevice device,
        IngestDocumentRequest doc, PosActor? actor, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var payload = IngestionPayload.Serialize(doc);
        var hash = IngestionPayload.Hash(doc);
        var conflicts = new List<IngestConflictNote>();
        var lineOutcomes = new List<IngestLineOutcome>();

        IngestDocumentResult Reject(string code, string reason,
            OfflineIngestion? ledger = null) => new(doc.ClientDocumentId,
            doc.DeviceSequence, "REJECTED", ledger?.ServerSaleId,
            doc.InvoiceNumber, ledger?.BusinessDate, code, reason,
            conflicts, lineOutcomes);

        // Duplicate detection beyond the idempotency key: same client
        // document on this device. Same payload → original outcome;
        // different payload → rejected mismatch + conflict, never overwrite.
        var existing = (await _ingestions.ListAsync(
            i => i.DeviceId == device.Id
                && i.ClientDocumentId == doc.ClientDocumentId,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        if (existing is not null)
        {
            existing.RecordAttempt(now);
            if (existing.PayloadHash == hash)
            {
                await _uow.SaveChangesAsync(ct);
                return new IngestDocumentResult(doc.ClientDocumentId,
                    doc.DeviceSequence,
                    existing.Status == OfflineIngestion.Accepted
                        ? "DUPLICATE" : "REJECTED",
                    existing.ServerSaleId, existing.InvoiceNumber,
                    existing.BusinessDate, existing.ReasonCode, existing.Reason,
                    conflicts, lineOutcomes);
            }
            await RaiseConflictAsync(device, doc, existing.Id,
                existing.ServerSaleId ?? doc.ClientDocumentId,
                SyncConflict.DuplicateMismatch,
                "Same client document re-uploaded with different content; " +
                "the original stands and the new payload was refused.",
                payload, ct);
            conflicts.Add(new IngestConflictNote(SyncConflict.DuplicateMismatch,
                "Payload differs from the original ingestion."));
            await _uow.SaveChangesAsync(ct);
            return Reject("DUPLICATE_MISMATCH",
                "This document was already ingested with different content. " +
                "The original stands; a manager must reconcile the device copy.",
                existing);
        }

        // Sequence reuse by a different document is a device fault: refuse.
        var sequenceClash = (await _ingestions.ListAsync(
            i => i.DeviceId == device.Id
                && i.DeviceSequence == doc.DeviceSequence,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        if (sequenceClash is not null)
        {
            // No second ledger row: (device, sequence) is unique — the
            // clash itself is the record, plus a typed conflict. The
            // document is refused with a reason the till can show; a
            // corrected document needs a fresh sequence.
            await RaiseConflictAsync(device, doc, sequenceClash.Id,
                doc.ClientDocumentId, SyncConflict.SequenceGap,
                $"Device sequence {doc.DeviceSequence} was reused by a " +
                $"different document (original {sequenceClash.ClientDocumentId}); " +
                "the reused document was refused.", payload, ct);
            conflicts.Add(new IngestConflictNote(SyncConflict.SequenceGap,
                "Device sequence reused by a different document."));
            await _uow.SaveChangesAsync(ct);
            return Reject("SEQUENCE_REUSED",
                $"Device sequence {doc.DeviceSequence} was already used by " +
                $"document {sequenceClash.ClientDocumentId}.",
                sequenceClash);
        }

        if (doc.ClientDocumentId == Guid.Empty || doc.DeviceSequence <= 0
            || string.IsNullOrWhiteSpace(doc.IdempotencyKey))
        {
            return Reject("VALIDATION",
                "ClientDocumentId, a positive DeviceSequence and an " +
                "IdempotencyKey are required for every offline document.");
        }
        var entry = await RecordLedgerAsync(device, doc, payload, hash, actor,
            now, ct);

        async Task<IngestDocumentResult> RejectAndSave(string code, string reason)
        {
            entry.Reject(code, reason);
            device.RecordIngestion(doc.DeviceSequence, now);
            await _uow.SaveChangesAsync(ct);
            return Reject(code, reason, entry);
        }

        // Bound to the enrolled device identity: store/till must be the
        // device's own binding, whatever the payload claims.
        if (doc.StoreId != device.StoreId
            || (device.TillId is { } till && doc.TillId != till))
        {
            return await RejectAndSave("DEVICE_MISMATCH",
                "Document store/till does not match this enrolled device's binding.");
        }

        var type = (doc.DocumentType ?? string.Empty).Trim().ToUpperInvariant();
        if (!OfflineIngestion.DocumentTypes.Contains(type))
        {
            return await RejectAndSave("UNSUPPORTED_DOCUMENT",
                $"Document type '{doc.DocumentType}' is not supported for ingestion.");
        }

        // Sequence gap: documents are missing between the last ingested
        // sequence and this one. Accept (never lose a paid sale) but raise
        // it — the missing documents must surface, not vanish.
        if (device.LastIngestedSequence > 0
            && doc.DeviceSequence > device.LastIngestedSequence + 1)
        {
            conflicts.Add(new IngestConflictNote(SyncConflict.SequenceGap,
                $"Sequences {device.LastIngestedSequence + 1}–{doc.DeviceSequence - 1} " +
                "have not been ingested from this device."));
        }

        // Clock skew / business-date assignment (S-E4.3).
        var clientBusinessDate = _businessDay.BusinessDate(doc.ClientCreatedAt);
        var businessDate = clientBusinessDate;
        if (doc.ClientCreatedAt > now.AddMinutes(_policy.ClockSkewMinutes))
        {
            conflicts.Add(new IngestConflictNote(SyncConflict.ClockSkew,
                $"Device clock is ahead of the server (client {doc.ClientCreatedAt:O}, " +
                $"server {now:O}); server business date assigned."));
            businessDate = _businessDay.BusinessDate(now);
        }
        else if (doc.ClientCreatedAt < now.AddHours(-_policy.LateAcceptHours))
        {
            conflicts.Add(new IngestConflictNote(SyncConflict.LateClosedDay,
                $"Document arrived {(now - doc.ClientCreatedAt).TotalHours:0}h after " +
                "capture, beyond the late-accept window; it lands on its own " +
                "business date for a manager to repost or accept as late."));
        }

        if (type != OfflineIngestion.SaleDocument)
        {
            return await IngestNonSaleAsync(device, doc, entry, type,
                businessDate, conflicts, lineOutcomes, now, ct);
        }

        // ---- SALE validation (atomic unit) ----
        if (string.IsNullOrWhiteSpace(doc.InvoiceNumber) || doc.Lines.Count == 0)
        {
            return await RejectAndSave("VALIDATION",
                "An offline sale needs an invoice number and at least one line.");
        }

        var saleLines = new List<SaleLine>();
        foreach (var line in doc.Lines)
        {
            var created = SaleLine.CreateAuthoritative(Guid.NewGuid(), line.SkuId,
                line.Qty, line.UnitPrice, line.Discount, line.TaxRate,
                line.BatchId, line.HsnCode, line.TaxInclusive,
                interState: false, cessRate: 0, "OFFLINE_CHARGED", null,
                doc.PackVersionUsed, line.UnitPrice, null);
            if (created.IsFailure)
            {
                return await RejectAndSave("VALIDATION", created.Error!.Message);
            }
            saleLines.Add(created.Value!);
        }
        // Line SaleId is provisional until the sale exists; rebuilt below.
        var derivedTotal = saleLines.Sum(l => l.LineTotal);
        if (Math.Abs(derivedTotal - doc.GrandTotal) > 0.01m)
        {
            return await RejectAndSave("TOTAL_MISMATCH",
                $"Client grand total {doc.GrandTotal} does not match the derived " +
                $"line total {derivedTotal}. Totals are derived, never typed.");
        }

        var payments = new List<SalePayment>();
        foreach (var payment in doc.Payments)
        {
            var created = SalePayment.Create(Guid.NewGuid(), payment.Method,
                payment.Amount, payment.Reference, payment.Status);
            if (created.IsFailure)
            {
                return await RejectAndSave("VALIDATION", created.Error!.Message);
            }
            payments.Add(created.Value!);
        }
        var covered = payments
            .Where(p => SalePayment.CountsTowardTotal(p.Status))
            .Sum(p => p.Amount);
        if (covered < derivedTotal)
        {
            return await RejectAndSave("PAYMENT_UNDERCOVERED",
                $"Payments of {covered} do not cover the sale total of {derivedTotal}.");
        }

        // Slice 10 Part B offline customer tenders: the goods/money moved,
        // so the sale is accepted — but CREDIT/POINTS/COUPON captured
        // against a stale pack balance are NEVER silently honoured
        // server-side (no debit/redeem posts from ingestion; earn only).
        // Each raises a typed conflict + exception case for a manager to
        // reconcile against Customer (debit/redeem with the sale id, or
        // reverse the sale). No silent double-spend.
        foreach (var payment in payments.Where(p =>
                     SalePayment.RequiresCustomer(p.Method)
                     && SalePayment.CountsTowardTotal(p.Status)))
        {
            var conflictType = payment.Method switch
            {
                SalePayment.Points => SyncConflict.LoyaltyRedeemOffline,
                SalePayment.Coupon => SyncConflict.CouponOffline,
                _ => SyncConflict.CreditOffline,
            };
            conflicts.Add(new IngestConflictNote(conflictType,
                doc.CustomerId is null
                    ? $"{payment.Method} tender of {payment.Amount} captured " +
                      "offline with NO customer attached — fail-closed: " +
                      "nothing was debited/redeemed server-side; a manager " +
                      "must identify the customer or reverse the sale."
                    : $"{payment.Method} tender of {payment.Amount} captured " +
                      $"offline against pack customer {doc.CustomerId} " +
                      $"(pack v{doc.PackVersionUsed?.ToString() ?? "?"}); " +
                      "balance was stale-labelled on device and nothing " +
                      "was debited/redeemed server-side yet — reconcile " +
                      "against Customer before treating it as settled."));
            if (payment.Method == SalePayment.Credit
                && doc.CustomerId.HasValue
                && !string.IsNullOrWhiteSpace(payment.Reference)
                && (!Guid.TryParse(payment.Reference, out var refCustomer)
                    || refCustomer != doc.CustomerId.Value))
            {
                conflicts.Add(new IngestConflictNote(SyncConflict.CreditOffline,
                    "CREDIT reference is not the attached customer id " +
                    "(free-text credit reference retired); reconcile manually."));
            }
        }
        if (doc.CustomerId.HasValue && _pack is not null)
        {
            var packCustomer = await _pack.GetItemAsync("ALL",
                MasterPackItem.Customer, doc.CustomerId.Value, ct);
            var packHasCustomers = packCustomer is not null
                || (await _pack.ListItemsAsync("ALL",
                    MasterPackItem.Customer, ct)).Count > 0;
            if (packHasCustomers && (packCustomer is null
                    || !packCustomer.IsSellable))
            {
                conflicts.Add(new IngestConflictNote(
                    SyncConflict.CustomerUnknownOffline,
                    $"Customer {doc.CustomerId} is not an ACTIVE customer " +
                    "in the current pack (unknown/merged/erased/inactive); " +
                    "earn/redeem/credit stay fail-closed until a manager " +
                    "resolves the identity (survivor pointer in the pack)."));
            }
        }

        // Legacy replay: a sale already on the server under this
        // invoice/idempotency key (pre-Slice-5 replay path). Same total →
        // duplicate ack; different total → mismatch, never a second sale.
        var priorSale = (await _sales.ListAsync(
            s => s.IdempotencyKey == doc.IdempotencyKey
                || s.InvoiceNumber == doc.InvoiceNumber,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        if (priorSale is not null)
        {
            if (priorSale.GrandTotal == derivedTotal
                && priorSale.InvoiceNumber == doc.InvoiceNumber)
            {
                entry.Accept(priorSale.Id, priorSale.BusinessDate ?? businessDate, 0);
                device.RecordIngestion(doc.DeviceSequence, now);
                await _uow.SaveChangesAsync(ct);
                return new IngestDocumentResult(doc.ClientDocumentId,
                    doc.DeviceSequence, "DUPLICATE", priorSale.Id,
                    priorSale.InvoiceNumber, entry.BusinessDate, null, null,
                    conflicts, lineOutcomes);
            }
            conflicts.Add(new IngestConflictNote(SyncConflict.DuplicateMismatch,
                $"Invoice {doc.InvoiceNumber} already exists on the server " +
                "with different content."));
            return await RejectAndSave("DUPLICATE_MISMATCH",
                $"Invoice {doc.InvoiceNumber} already exists with a different total.");
        }

        // Day-session assignment: open session attaches; closed/unknown
        // session → late sale on its business date, closed Z untouched.
        Guid? sessionId = null;
        if (doc.DaySessionId is { } claimed)
        {
            var session = await _sessions.GetByIdAsync(claimed, ct);
            if (session is not null && session.StoreId == device.StoreId
                && session.TillId == doc.TillId)
            {
                if (session.Status == DaySession.Open)
                {
                    sessionId = session.Id;
                    businessDate = session.BusinessDate;
                }
                else if (!conflicts.Any(c =>
                             c.ConflictType == SyncConflict.LateClosedDay))
                {
                    conflicts.Add(new IngestConflictNote(SyncConflict.LateClosedDay,
                        $"Day session for {session.BusinessDate} is already closed; " +
                        "the sale lands on its business date unattached — the " +
                        "closed day/Z is not rewritten. A manager reposts it " +
                        "into an open session or accepts it as late."));
                    businessDate = session.BusinessDate;
                }
            }
            else
            {
                conflicts.Add(new IngestConflictNote(SyncConflict.LateClosedDay,
                    "Claimed day session is unknown or belongs to another " +
                    "till; the sale lands on its business date unattached."));
            }
        }

        // Per-line revalidation against the current pack/assortment.
        var priceListId = await DeviceCommandHelpers.EffectivePriceListAsync(
            _assignments, device, ct);
        var hsnRates = await HsnRatesAsync(ct);
        foreach (var line in doc.Lines)
        {
            lineOutcomes.Add(await RevalidateLineAsync(device, line,
                priceListId, hsnRates, conflicts, ct));
        }

        var saleResult = Sale.CreateIngested(doc.InvoiceNumber!, doc.StoreId,
            doc.TillId, sessionId, doc.CustomerId, doc.IdempotencyKey,
            device.Id, doc.ClientDocumentId, doc.DeviceSequence, businessDate,
            now);
        if (saleResult.IsFailure)
        {
            return await RejectAndSave("VALIDATION", saleResult.Error!.Message);
        }
        var sale = saleResult.Value!;
        var finalLines = doc.Lines.Select(line => SaleLine.CreateAuthoritative(
            sale.Id, line.SkuId, line.Qty, line.UnitPrice, line.Discount,
            line.TaxRate, line.BatchId, line.HsnCode, line.TaxInclusive,
            interState: false, cessRate: 0, "OFFLINE_CHARGED", null,
            doc.PackVersionUsed, line.UnitPrice, null).Value!).ToList();
        var finalPayments = doc.Payments.Select(payment =>
        {
            var created = SalePayment.Create(
                sale.Id, payment.Method, payment.Amount, payment.Reference,
                payment.Status).Value!;
            created.SetDueDate(payment.DueDate);
            return created;
        }).ToList();
        if (doc.CustomerId.HasValue
            && !string.IsNullOrWhiteSpace(doc.CustomerPhone))
        {
            sale.AttachCustomer(doc.CustomerId, doc.CustomerPhone,
                allowAfterCompletion: false);
        }
        sale.RecalculateIngested(finalLines);
        if ((actor?.UserId ?? doc.CashierId) is { } cashier
            && cashier != Guid.Empty)
            sale.StampCashier(cashier, null, isTraining: false);
        var completed = sale.Complete();
        if (completed.IsFailure)
        {
            return await RejectAndSave("VALIDATION", completed.Error!.Message);
        }

        _sales.Add(sale);
        foreach (var line in finalLines) _lines.Add(line);
        foreach (var payment in finalPayments) _payments.Add(payment);

        foreach (var note in conflicts)
        {
            await RaiseConflictAsync(device, doc, entry.Id, sale.Id,
                note.ConflictType, note.Detail, payload, ct);
        }

        entry.Accept(sale.Id, businessDate, conflicts.Count);
        device.RecordIngestion(doc.DeviceSequence, now);
        if (doc.Override is { Reason: { } overrideReason }
            && !string.IsNullOrWhiteSpace(overrideReason)
            && (actor?.UserId ?? doc.CashierId) is { } auditActor
            && auditActor != Guid.Empty)
        {
            _audit?.Add(PosAuditLog.Create(device.StoreId, device.TillId,
                auditActor, doc.Override.ApproverId, "OFFLINE_OVERRIDE_USED",
                "Sale", sale.Id, overrideReason,
                $"approver={doc.Override.ApproverName} invoice={doc.InvoiceNumber}").Value!);
        }

        await _outbox.AddAsync("Sale", sale.Id, nameof(PosSaleCompleted),
            new PosSaleCompleted(_tenant.TenantId, sale.Id, sale.InvoiceNumber,
                sale.StoreId, sale.TillId, sale.DaySessionId ?? Guid.Empty,
                sale.GrandTotal,
                finalLines.Select(l => new PosSaleLineItem(l.SkuId, l.Qty,
                    l.BatchId, l.LineTotal, l.HsnCode, l.TaxRate, l.TaxableValue,
                    l.CgstAmount, l.SgstAmount, l.IgstAmount, l.CessAmount)).ToList(), now,
                sale.CustomerId, sale.TaxTotal,
                finalPayments.Where(x => SalePayment.CountsTowardTotal(x.Status))
                    .Select(x => new PosTenderItem(x.Method, x.Amount, x.Reference)).ToList(),
                finalLines.Sum(l => l.TaxableValue), finalLines.Sum(l => l.CgstAmount),
                finalLines.Sum(l => l.SgstAmount), finalLines.Sum(l => l.IgstAmount),
                finalLines.Sum(l => l.CessAmount), sale.DiscountTotal), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            // Concurrent replay won the race: the document is on the server
            // exactly once; report duplicate rather than double-posting.
            return new IngestDocumentResult(doc.ClientDocumentId,
                doc.DeviceSequence, "DUPLICATE", null, doc.InvoiceNumber,
                businessDate, null,
                "Already ingested by a concurrent upload.", conflicts,
                lineOutcomes);
        }

        return new IngestDocumentResult(doc.ClientDocumentId, doc.DeviceSequence,
            conflicts.Count > 0 ? "ACCEPTED_WITH_CONFLICTS" : "ACCEPTED",
            sale.Id, sale.InvoiceNumber, businessDate, null, null,
            conflicts, lineOutcomes);
    }

    private async Task<IngestDocumentResult> IngestNonSaleAsync(
        EnrolledDevice device, IngestDocumentRequest doc,
        OfflineIngestion entry, string type, DateOnly businessDate,
        List<IngestConflictNote> conflicts,
        List<IngestLineOutcome> lineOutcomes, DateTimeOffset now,
        CancellationToken ct)
    {
        // Offline returns are capped (S-E4.5): above the cap the document
        // is refused with a reason and stays on the device for a manager.
        if (type == OfflineIngestion.ReturnDocument
            && doc.GrandTotal > _policy.OfflineReturnCap)
        {
            entry.Reject("RETURN_OVER_CAP",
                $"Offline return of {doc.GrandTotal} exceeds the offline cap " +
                $"of {_policy.OfflineReturnCap}. Process it online with a manager.");
            device.RecordIngestion(doc.DeviceSequence, now);
            await _uow.SaveChangesAsync(ct);
            return new IngestDocumentResult(doc.ClientDocumentId,
                doc.DeviceSequence, "REJECTED", null, doc.InvoiceNumber,
                businessDate, entry.ReasonCode, entry.Reason, conflicts,
                lineOutcomes);
        }

        // Slice 14: offline RETURN must name the source sale and carry
        // scanned lines, or Returns would have to guess — refused here
        // with a reason, document stays on the device for a manager.
        if (type == OfflineIngestion.ReturnDocument
            && (!Guid.TryParse(doc.Reference, out var returnSaleId)
                || returnSaleId == Guid.Empty
                || doc.Lines.Count == 0
                || doc.Lines.Any(l => l.SkuId == Guid.Empty || l.Qty <= 0)))
        {
            entry.Reject("RETURN_INCOMPLETE",
                "Offline return needs the source sale id as reference and " +
                "scanned lines (SKU + qty). Process it online with a manager " +
                "or recapture it with lines.");
            device.RecordIngestion(doc.DeviceSequence, now);
            await _uow.SaveChangesAsync(ct);
            return new IngestDocumentResult(doc.ClientDocumentId,
                doc.DeviceSequence, "REJECTED", null, doc.InvoiceNumber,
                businessDate, entry.ReasonCode, entry.Reason, conflicts,
                lineOutcomes);
        }

        // Handheld stock documents must carry their scanned lines
        // (Slice 7): a line-less count/receive/pick/deduct cannot post
        // downstream and is refused here with a reason, never guessed.
        if (type is OfflineIngestion.CountDocument
                or OfflineIngestion.ReceiveDraftDocument
                or OfflineIngestion.PickConfirmDocument
                or OfflineIngestion.ScanDeductDocument)
        {
            if (doc.Lines.Count == 0 || doc.Lines.Any(l =>
                    l.SkuId == Guid.Empty || l.Qty < 0
                    || (type != OfflineIngestion.CountDocument && l.Qty == 0)))
            {
                entry.Reject("VALIDATION",
                    $"{type} needs scanned lines with a SKU and a " +
                    (type == OfflineIngestion.CountDocument
                        ? "counted quantity (zero is a real count)."
                        : "positive quantity."));
                device.RecordIngestion(doc.DeviceSequence, now);
                await _uow.SaveChangesAsync(ct);
                return new IngestDocumentResult(doc.ClientDocumentId,
                    doc.DeviceSequence, "REJECTED", null, doc.InvoiceNumber,
                    businessDate, entry.ReasonCode, entry.Reason, conflicts,
                    lineOutcomes);
            }
        }

        foreach (var note in conflicts)
        {
            await RaiseConflictAsync(device, doc, entry.Id,
                doc.ClientDocumentId, note.ConflictType, note.Detail,
                entry.Payload, ct);
        }
        entry.Accept(null, businessDate, conflicts.Count);
        device.RecordIngestion(doc.DeviceSequence, now);
        await _outbox.AddAsync("OfflineIngestion", entry.Id,
            nameof(PosOfflineDocumentIngested),
            new PosOfflineDocumentIngested(_tenant.TenantId, entry.Id,
                device.Id, device.StoreId, type, doc.ClientDocumentId,
                doc.DeviceSequence, doc.GrandTotal, doc.Reference, now,
                doc.Lines.Select(l => new PosOfflineDocumentLineItem(
                    l.SkuId, l.Qty, l.BatchId, l.ReferenceLineId,
                    l.LocationId, l.CartonCode)).ToList(),
                doc.CashierId), ct);
        await _uow.SaveChangesAsync(ct);
        return new IngestDocumentResult(doc.ClientDocumentId, doc.DeviceSequence,
            conflicts.Count > 0 ? "ACCEPTED_WITH_CONFLICTS" : "ACCEPTED",
            null, doc.InvoiceNumber, businessDate, null, null, conflicts,
            lineOutcomes);
    }

    private async Task<OfflineIngestion> RecordLedgerAsync(EnrolledDevice device,
        IngestDocumentRequest doc, string payload, string hash, PosActor? actor,
        DateTimeOffset now, CancellationToken ct)
    {
        var created = OfflineIngestion.Create(device.Id, doc.StoreId, doc.TillId,
            doc.DocumentType, doc.ClientDocumentId, doc.DeviceSequence,
            doc.IdempotencyKey, doc.InvoiceNumber, hash, payload,
            doc.DaySessionId, doc.ClientCreatedAt, doc.PackVersionUsed,
            actor?.UserId ?? doc.CashierId, doc.GrandTotal, now);
        // Shape was pre-validated by the caller; the ledger row is the
        // durable record of this document from here on.
        var entry = created.Value!;
        _ingestions.Add(entry);
        await Task.CompletedTask;
        return entry;
    }

    private async Task RaiseConflictAsync(EnrolledDevice device,
        IngestDocumentRequest doc, Guid ingestionId, Guid documentId,
        string conflictType, string detail, string payload, CancellationToken ct)
    {
        // Repeated replays of the same fault must not spam conflicts /
        // exception cases: one OPEN conflict per ingestion + type.
        var open = (await _conflicts.ListAsync(
            c => c.IngestionId == ingestionId
                && c.ConflictType == conflictType
                && c.Status == SyncConflict.Open,
            new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
        if (open is not null) return;
        var created = SyncConflict.Create(
            doc.DocumentType.Trim().ToUpperInvariant(), documentId, payload,
            null, conflictType, device.Id, ingestionId, detail);
        if (created.IsFailure) return;
        var conflict = created.Value!;
        _conflicts.Add(conflict);
        await _outbox.AddAsync("SyncConflict", conflict.Id,
            nameof(PosSyncConflictRaised),
            new PosSyncConflictRaised(_tenant.TenantId, conflict.Id,
                conflict.DocumentType, conflict.DocumentId, _clock.GetUtcNow(),
                conflictType, device.StoreId, device.TillId, device.Id,
                documentId, detail), ct);
    }

    private async Task<Dictionary<string, decimal>> HsnRatesAsync(CancellationToken ct)
    {
        var rates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (_pack is null) return rates;
        foreach (var item in await _pack.ListItemsAsync("ALL", MasterPackItem.Hsn, ct))
        {
            try
            {
                using var json = JsonDocument.Parse(item.Payload);
                var root = json.RootElement;
                if (root.TryGetProperty("hsnCode", out var code)
                    && code.GetString() is { } hsn
                    && root.TryGetProperty("gstRate", out var rate)
                    && rate.ValueKind == JsonValueKind.Number)
                {
                    rates[hsn] = rate.GetDecimal();
                }
            }
            catch (JsonException)
            {
                // A malformed pack payload must not break ingestion.
            }
        }
        return rates;
    }

    private async Task<IngestLineOutcome> RevalidateLineAsync(
        EnrolledDevice device, IngestLineRequest line, Guid? priceListId,
        Dictionary<string, decimal> hsnRates,
        List<IngestConflictNote> conflicts, CancellationToken ct)
    {
        var priceOutcome = "NO_PACK_PRICE";
        decimal? packPrice = null;
        var taxOutcome = "NO_PACK_TAX";
        decimal? packTaxRate = null;
        var sellability = "SELLABLE";

        MasterPackItem? skuItem = null;
        if (_pack is not null)
        {
            skuItem = await _pack.GetSkuItemAsync(line.SkuId, ct);
            if (skuItem is null)
            {
                // Only a verdict when the pack has actually synced SKUs;
                // an empty pack (never propagated) cannot judge.
                var packHasSkus = (await _pack.ListItemsAsync("ALL",
                    MasterPackItem.Sku, ct)).Count > 0;
                sellability = packHasSkus ? "UNKNOWN_SKU" : "NO_PACK";
                if (packHasSkus)
                {
                    conflicts.Add(new IngestConflictNote(SyncConflict.UnknownSkuSold,
                        $"SKU {line.SkuId} is not in the master pack; the sale " +
                        "stands (goods and money moved) and needs master-data repair."));
                }
            }
            else if (!skuItem.IsSellable)
            {
                sellability = "BLOCKED";
                conflicts.Add(new IngestConflictNote(SyncConflict.BlockedSkuSold,
                    $"SKU {line.SkuId} is blocked/deactivated in the current " +
                    "pack but was sold offline; charged price stands, a " +
                    "manager decides (accept or reverse)."));
            }

            if (priceListId is { } listId)
            {
                var priceItem = await _pack.GetPriceItemAsync(listId, line.SkuId, ct);
                if (priceItem is not null)
                {
                    packPrice = ReadDecimal(priceItem.Payload, "sellingPrice");
                    if (packPrice is { } expected)
                    {
                        priceOutcome = expected == line.UnitPrice
                            ? "MATCH" : "VARIANCE";
                        if (priceOutcome == "VARIANCE")
                        {
                            conflicts.Add(new IngestConflictNote(
                                SyncConflict.PriceVariance,
                                $"SKU {line.SkuId} charged {line.UnitPrice}, " +
                                $"current pack price {expected}. The charged " +
                                "price stands; masters are server-wins for " +
                                "future sales."));
                        }
                    }
                }
            }

            if (skuItem is not null)
            {
                var hsn = ReadString(skuItem.Payload, "hsnCode");
                if (hsn is not null && hsnRates.TryGetValue(hsn, out var rate))
                {
                    packTaxRate = rate;
                    taxOutcome = rate == line.TaxRate ? "MATCH" : "VARIANCE";
                    if (taxOutcome == "VARIANCE")
                    {
                        conflicts.Add(new IngestConflictNote(
                            SyncConflict.TaxVariance,
                            $"SKU {line.SkuId} taxed at {line.TaxRate}%, pack " +
                            $"HSN {hsn} rate is {rate}%. The charged tax stands."));
                    }
                }
            }
        }

        if (_assortment is not null)
        {
            var row = (await _assortment.ListAsync(
                a => a.StoreId == device.StoreId && a.SkuId == line.SkuId,
                new PaginationParams(1, 1), ct)).Items.FirstOrDefault();
            if (row is not null && !row.IsSellable)
            {
                sellability = row.Status;
                conflicts.Add(new IngestConflictNote(
                    row.IsForced ? SyncConflict.BlockedSkuSold
                        : SyncConflict.UnlistedSkuSold,
                    $"SKU {line.SkuId} is {row.Status} at this store" +
                    (row.Reason is null ? "." : $": {row.Reason}.")));
            }
            else if (row is null)
            {
                var any = await _assortment.ListAsync(
                    a => a.StoreId == device.StoreId,
                    new PaginationParams(1, 1), ct);
                if (any.Total > 0 && sellability == "SELLABLE")
                {
                    sellability = "UNLISTED";
                    conflicts.Add(new IngestConflictNote(
                        SyncConflict.UnlistedSkuSold,
                        $"SKU {line.SkuId} is not listed in this store's assortment."));
                }
            }
        }

        // Oversell risk: the till's stock snapshot at capture did not cover
        // the quantity (negative stock is disallowed, Gate G1). The sale
        // stands; Inventory's leg and this exception make it visible.
        if (line.StockSnapshotQty is { } snapshot && line.Qty > snapshot)
        {
            conflicts.Add(new IngestConflictNote(SyncConflict.OversellRisk,
                $"SKU {line.SkuId} sold {line.Qty} against a stock snapshot " +
                $"of {snapshot}; stock may go short on posting."));
        }

        return new IngestLineOutcome(line.SkuId, priceOutcome, packPrice,
            line.UnitPrice, taxOutcome, packTaxRate, line.TaxRate, sellability);
    }

    private static decimal? ReadDecimal(string payload, string property)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            return json.RootElement.TryGetProperty(property, out var value)
                && value.ValueKind == JsonValueKind.Number
                ? value.GetDecimal() : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? ReadString(string payload, string property)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            return json.RootElement.TryGetProperty(property, out var value)
                && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
        }
        catch (JsonException) { return null; }
    }
}
