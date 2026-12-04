using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Commands.ScrapRecords;

/// <summary>
/// Records material scrapped during manufacturing, with a reason code. The
/// work order must be IN_PROGRESS or QC_PENDING. Scrap never reaches finished
/// stock and is never edited — a wrong record is corrected by a new record.
/// </summary>
public sealed record RecordScrapCommand(RecordScrapRequest Request) : ICommand<ScrapRecordResponse>;

public sealed class RecordScrapCommandValidator : AbstractValidator<RecordScrapCommand>
{
    public RecordScrapCommandValidator()
    {
        RuleFor(x => x.Request.WoId).NotEmpty();
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.Qty).GreaterThan(0);
        RuleFor(x => x.Request.ReasonCode).NotEmpty().MaximumLength(64);
    }
}

public sealed class RecordScrapCommandHandler : IRequestHandler<RecordScrapCommand, Result<ScrapRecordResponse>>
{
    private readonly IScrapRecordRepository _scrap;
    private readonly IWorkOrderRepository _workOrders;
    private readonly IUnitOfWork _uow;

    public RecordScrapCommandHandler(IScrapRecordRepository scrap,
        IWorkOrderRepository workOrders, IUnitOfWork uow)
    {
        _scrap = scrap;
        _workOrders = workOrders;
        _uow = uow;
    }

    public async Task<Result<ScrapRecordResponse>> Handle(RecordScrapCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var workOrder = await _workOrders.GetByIdAsync(request.WoId, ct);
        if (workOrder is null)
        {
            return Result<ScrapRecordResponse>.Failure(Errors.Validation("Work order does not exist."));
        }

        if (workOrder.Status is not (Domain.WorkOrder.InProgress or Domain.WorkOrder.QcPending))
        {
            return Result<ScrapRecordResponse>.Failure(Errors.Validation(
                $"Scrap can only be recorded against an IN_PROGRESS or QC_PENDING work order (current status: {workOrder.Status})."));
        }

        var created = Domain.ScrapRecord.Create(request.WoId, request.SkuId, request.Qty, request.ReasonCode);
        if (created.IsFailure)
        {
            return Result<ScrapRecordResponse>.Failure(created.Error!);
        }

        var scrap = created.Value!;
        _scrap.Add(scrap);
        await _uow.SaveChangesAsync(ct);
        return Result<ScrapRecordResponse>.Success(ScrapRecordResponse.From(scrap));
    }
}
