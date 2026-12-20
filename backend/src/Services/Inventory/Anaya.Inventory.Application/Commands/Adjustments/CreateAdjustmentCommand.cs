using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.Adjustments;

/// <summary>
/// Creates a manual stock correction in DRAFT. The reason code must name an
/// existing row in reason_codes (category ADJUSTMENT). Nothing moves until the
/// adjustment is approved and posted — creation changes no balance and writes
/// no ledger row.
/// </summary>
public sealed record CreateAdjustmentCommand(CreateAdjustmentRequest Request, Guid? CreatedBy = null)
    : ICommand<StockAdjustmentResponse>;

public sealed class CreateAdjustmentCommandValidator : AbstractValidator<CreateAdjustmentCommand>
{
    public CreateAdjustmentCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.QtyDelta).NotEqual(0);
        RuleFor(x => x.Request.ReasonCode).NotEmpty();
    }
}

public sealed class CreateAdjustmentCommandHandler : IRequestHandler<CreateAdjustmentCommand, Result<StockAdjustmentResponse>>
{
    private readonly IStockAdjustmentRepository _adjustments;
    private readonly IReasonCodeRepository _reasonCodes;
    private readonly IUnitOfWork _uow;

    public CreateAdjustmentCommandHandler(IStockAdjustmentRepository adjustments,
        IReasonCodeRepository reasonCodes, IUnitOfWork uow)
    {
        _adjustments = adjustments;
        _reasonCodes = reasonCodes;
        _uow = uow;
    }

    public async Task<Result<StockAdjustmentResponse>> Handle(CreateAdjustmentCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (!await _reasonCodes.ExistsAsync(r => r.Code == request.ReasonCode
            && r.Category == Domain.ReasonCode.Adjustment, ct))
        {
            return Result<StockAdjustmentResponse>.Failure(Errors.Validation(
                $"ReasonCode {request.ReasonCode} does not exist for category ADJUSTMENT."));
        }

        var created = Domain.StockAdjustment.Create(request.SkuId, request.StoreId,
            request.QtyDelta, request.ReasonCode, request.BatchId);
        if (created.IsFailure)
        {
            return Result<StockAdjustmentResponse>.Failure(created.Error!);
        }

        created.Value!.CreatedBy = cmd.CreatedBy;
        _adjustments.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<StockAdjustmentResponse>.Success(StockAdjustmentResponse.From(created.Value!));
    }
}
