using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Inventory.Application.Services;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.CycleCounts;

/// <summary>
/// Posts a COMPLETED count: every line with a non-zero variance applies its
/// variance to the balance through an ADJUSTMENT ledger row (document type
/// CYCLE_COUNT), in one transaction, and <c>InventoryStockAdjusted</c> is
/// emitted per adjusted line. The count itself, completed by a person, is the
/// approval — posting does NOT create separate StockAdjustment rows. A line
/// whose negative variance would take physical stock below zero fails the
/// whole posting — nothing is saved.
/// </summary>
public sealed record PostCycleCountCommand(Guid CycleCountId, Guid? PostedBy = null) : ICommand<CycleCountResponse>;

public sealed class PostCycleCountCommandValidator : AbstractValidator<PostCycleCountCommand>
{
    public PostCycleCountCommandValidator()
    {
        RuleFor(x => x.CycleCountId).NotEmpty();
    }
}

public sealed class PostCycleCountCommandHandler : IRequestHandler<PostCycleCountCommand, Result<CycleCountResponse>>
{
    private readonly ICycleCountRepository _counts;
    private readonly ICycleCountLineRepository _lines;
    private readonly StockPostingService _posting;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public PostCycleCountCommandHandler(ICycleCountRepository counts, ICycleCountLineRepository lines,
        StockPostingService posting, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _counts = counts;
        _lines = lines;
        _posting = posting;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CycleCountResponse>> Handle(PostCycleCountCommand cmd, CancellationToken ct)
    {
        var count = await _counts.GetByIdAsync(cmd.CycleCountId, ct);
        if (count is null)
        {
            return Result<CycleCountResponse>.Failure(Errors.NotFound("CycleCount"));
        }

        var posted = count.Post(cmd.PostedBy);
        if (posted.IsFailure)
        {
            return Result<CycleCountResponse>.Failure(posted.Error!);
        }

        // Full-line posting (S-E6.4): page through every line — a count
        // beyond 100 lines posts completely, never silently truncated.
        var allLines = new List<Domain.CycleCountLine>();
        var pageNumber = 1;
        while (true)
        {
            var result = await _lines.ListAsync(
                l => l.CycleCountId == cmd.CycleCountId,
                new PaginationParams(pageNumber, 100), ct);
            allLines.AddRange(result.Items);
            if (allLines.Count >= result.Total || result.Items.Count == 0)
                break;
            pageNumber++;
        }
        // S-E8.6 variance approval / SoD: out-of-tolerance variance cannot be
        // posted by the person who counted it.
        if (cmd.PostedBy.HasValue && count.CountedBy.HasValue
            && cmd.PostedBy.Value == count.CountedBy.Value
            && allLines.Any(l => l.IsOutOfTolerance))
        {
            return Result<CycleCountResponse>.Failure(Errors.Validation(
                "Out-of-tolerance cycle-count variance needs a poster other than the counter (segregation of duties)."));
        }
        foreach (var line in allLines)
        {
            // The variance is counted − system. The database mirrors it in
            // the generated variance_qty column, but computing it here keeps
            // the rule true wherever the lines come from.
            var variance = line.CountedQty - line.SystemQty;
            if (variance == 0)
            {
                continue;
            }

            var row = await _posting.PostAdjustmentAsync(line.SkuId, count.StoreId,
                "CYCLE_COUNT", count.Id, null, variance, null, line.BatchId, null, ct);
            if (row.IsFailure)
            {
                return Result<CycleCountResponse>.Failure(row.Error!);
            }

            await _outbox.AddAsync("CycleCount", count.Id, nameof(InventoryStockAdjusted),
                new InventoryStockAdjusted(_tenant.TenantId, null, line.SkuId, count.StoreId,
                    variance, "CYCLE_COUNT", DateTimeOffset.UtcNow), ct);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<CycleCountResponse>.Success(CycleCountResponse.From(count));
    }
}
