using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.CycleCounts;

/// <summary>
/// Records one counted line (system quantity against counted quantity) while
/// the count is IN_PROGRESS. A SKU can appear only once per count — a second
/// line for the same SKU returns 409; recount the existing line instead (the
/// Api/Tests agents should add a Recount line command if they need it —
/// <c>CycleCountLine.Recount</c> exists on the entity).
/// </summary>
public sealed record AddCycleCountLineCommand(Guid CycleCountId, AddCycleCountLineRequest Request)
    : ICommand<CycleCountLineResponse>;

public sealed class AddCycleCountLineCommandValidator : AbstractValidator<AddCycleCountLineCommand>
{
    public AddCycleCountLineCommandValidator()
    {
        RuleFor(x => x.CycleCountId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.SystemQty).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.CountedQty).GreaterThanOrEqualTo(0);
    }
}

public sealed class AddCycleCountLineCommandHandler : IRequestHandler<AddCycleCountLineCommand, Result<CycleCountLineResponse>>
{
    private readonly ICycleCountRepository _counts;
    private readonly ICycleCountLineRepository _lines;
    private readonly IStockBalanceRepository? _balances;
    private readonly IUnitOfWork _uow;

    public AddCycleCountLineCommandHandler(ICycleCountRepository counts, ICycleCountLineRepository lines,
        IUnitOfWork uow, IStockBalanceRepository? balances = null)
    {
        _counts = counts;
        _lines = lines;
        _uow = uow;
        _balances = balances;
    }

    public async Task<Result<CycleCountLineResponse>> Handle(AddCycleCountLineCommand cmd, CancellationToken ct)
    {
        var count = await _counts.GetByIdAsync(cmd.CycleCountId, ct);
        if (count is null)
        {
            return Result<CycleCountLineResponse>.Failure(Errors.NotFound("CycleCount"));
        }

        if (count.Status != Domain.CycleCount.InProgress)
        {
            return Result<CycleCountLineResponse>.Failure(Errors.Validation(
                $"Lines can only be recorded while the count is IN_PROGRESS (current status: {count.Status})."));
        }

        if (await _lines.ExistsAsync(l => l.CycleCountId == cmd.CycleCountId
            && l.SkuId == cmd.Request.SkuId, ct))
        {
            return Result<CycleCountLineResponse>.Failure(Errors.Conflict(
                "This SKU already has a line in this count."));
        }

        // Blind count integrity (Slice 7, S-E6.4): when the balance
        // repository is wired (production DI), SystemQty is the server
        // snapshot of physical stock — the caller's figure is ignored, so
        // variance cannot be fabricated. The counted quantity is the only
        // thing the counter supplies.
        var systemQty = cmd.Request.SystemQty;
        if (_balances is not null)
        {
            var balance = await _balances.GetBySkuStoreAsync(
                cmd.Request.SkuId, count.StoreId, ct);
            systemQty = balance?.PhysicalQty ?? 0m;
        }
        var created = Domain.CycleCountLine.Create(cmd.CycleCountId, cmd.Request.SkuId,
            systemQty, cmd.Request.CountedQty);
        if (created.IsFailure)
        {
            return Result<CycleCountLineResponse>.Failure(created.Error!);
        }

        created.Value!.SetBatch(cmd.Request.BatchId);
        _lines.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<CycleCountLineResponse>.Success(CycleCountLineResponse.From(created.Value!));
    }
}
