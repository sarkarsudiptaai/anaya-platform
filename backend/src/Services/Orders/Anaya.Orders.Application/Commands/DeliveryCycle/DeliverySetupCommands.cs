using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Commands.DeliveryCycle;

// Slice 9 setup masters (S-E7.1/S-E7.10): slots, serviceability, charge rules.

public sealed record CreateDeliverySlotCommand(CreateDeliverySlotRequest Request)
    : ICommand<DeliverySlotResponse>;
public sealed class CreateDeliverySlotCommandValidator : AbstractValidator<CreateDeliverySlotCommand>
{
    public CreateDeliverySlotCommandValidator()
    {
        RuleFor(x => x.Request.Capacity).GreaterThan(0);
        RuleFor(x => x.Request.SlotDate).NotEqual(default(DateOnly));
    }
}
public sealed class CreateDeliverySlotCommandHandler
    : IRequestHandler<CreateDeliverySlotCommand, Result<DeliverySlotResponse>>
{
    private readonly IDeliverySlotRepository _slots;
    private readonly IUnitOfWork _uow;
    public CreateDeliverySlotCommandHandler(IDeliverySlotRepository slots, IUnitOfWork uow)
    { _slots = slots; _uow = uow; }

    public async Task<Result<DeliverySlotResponse>> Handle(CreateDeliverySlotCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        var created = Domain.DeliverySlot.Create(r.StoreId, r.SlotDate, r.StartTime, r.EndTime, r.Capacity);
        if (created.IsFailure) return Result<DeliverySlotResponse>.Failure(created.Error!);
        _slots.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<DeliverySlotResponse>.Success(DeliverySlotResponse.From(created.Value!));
    }
}

public sealed record CreateServiceableAreaCommand(CreateServiceableAreaRequest Request)
    : ICommand<ServiceableAreaResponse>;
public sealed class CreateServiceableAreaCommandValidator : AbstractValidator<CreateServiceableAreaCommand>
{
    public CreateServiceableAreaCommandValidator()
    {
        RuleFor(x => x.Request.Pincode).NotEmpty().MaximumLength(10);
    }
}
public sealed class CreateServiceableAreaCommandHandler
    : IRequestHandler<CreateServiceableAreaCommand, Result<ServiceableAreaResponse>>
{
    private readonly IServiceableAreaRepository _areas;
    private readonly IUnitOfWork _uow;
    public CreateServiceableAreaCommandHandler(IServiceableAreaRepository areas, IUnitOfWork uow)
    { _areas = areas; _uow = uow; }

    public async Task<Result<ServiceableAreaResponse>> Handle(CreateServiceableAreaCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        if (await _areas.ExistsAsync(a => a.Pincode == r.Pincode.Trim() && a.StoreId == r.StoreId && a.IsActive, ct))
            return Result<ServiceableAreaResponse>.Failure(Errors.Conflict(
                $"Pincode {r.Pincode} is already serviceable for this store scope."));
        var created = Domain.ServiceableArea.Create(r.Pincode, r.StoreId, r.AreaName);
        if (created.IsFailure) return Result<ServiceableAreaResponse>.Failure(created.Error!);
        _areas.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<ServiceableAreaResponse>.Success(ServiceableAreaResponse.From(created.Value!));
    }
}

public sealed record CreateDeliveryChargeRuleCommand(CreateDeliveryChargeRuleRequest Request)
    : ICommand<DeliveryChargeRuleResponse>;
public sealed class CreateDeliveryChargeRuleCommandValidator : AbstractValidator<CreateDeliveryChargeRuleCommand>
{
    public CreateDeliveryChargeRuleCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.FlatCharge).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Request.CodFee).GreaterThanOrEqualTo(0);
    }
}
public sealed class CreateDeliveryChargeRuleCommandHandler
    : IRequestHandler<CreateDeliveryChargeRuleCommand, Result<DeliveryChargeRuleResponse>>
{
    private readonly IDeliveryChargeRuleRepository _rules;
    private readonly IUnitOfWork _uow;
    public CreateDeliveryChargeRuleCommandHandler(IDeliveryChargeRuleRepository rules, IUnitOfWork uow)
    { _rules = rules; _uow = uow; }

    public async Task<Result<DeliveryChargeRuleResponse>> Handle(CreateDeliveryChargeRuleCommand cmd, CancellationToken ct)
    {
        var r = cmd.Request;
        if (await _rules.ExistsAsync(x => x.Code == r.Code.Trim() && x.IsActive, ct))
            return Result<DeliveryChargeRuleResponse>.Failure(Errors.Conflict(
                $"Charge rule {r.Code} already exists."));
        var created = Domain.DeliveryChargeRule.Create(r.Code, r.FlatCharge,
            r.FreeAboveAmount, r.CodFee, r.PerKmCharge, r.SlotSurcharge);
        if (created.IsFailure) return Result<DeliveryChargeRuleResponse>.Failure(created.Error!);
        _rules.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<DeliveryChargeRuleResponse>.Success(DeliveryChargeRuleResponse.From(created.Value!));
    }
}

/// <summary>
/// Sets home-delivery details on a DRAFT order (S-E7.1): address/contact/
/// slot/source recorded; serviceability checked against the pincode master
/// (fail-closed — an unlisted pincode is not serviceable); delivery charge
/// + COD fee derived from the charge rule (S-E7.10), never typed. Slot
/// capacity is booked at confirm, not here, so a draft cannot squat a slot.
/// </summary>
public sealed record SetDeliveryDetailsCommand(Guid OrderId, SetDeliveryDetailsRequest Request)
    : ICommand<OrderResponse>;
public sealed class SetDeliveryDetailsCommandValidator : AbstractValidator<SetDeliveryDetailsCommand>
{
    public SetDeliveryDetailsCommandValidator()
    {
        RuleFor(x => x.OrderId).NotEmpty();
        RuleFor(x => x.Request.FulfilmentType).NotEmpty();
        RuleFor(x => x.Request.PaymentMode).NotEmpty();
    }
}
public sealed class SetDeliveryDetailsCommandHandler
    : IRequestHandler<SetDeliveryDetailsCommand, Result<OrderResponse>>
{
    private readonly IOrderRepository _orders;
    private readonly IOrderLineRepository _lines;
    private readonly IServiceableAreaRepository _areas;
    private readonly IDeliverySlotRepository _slots;
    private readonly IDeliveryChargeRuleRepository _rules;
    private readonly IUnitOfWork _uow;

    public SetDeliveryDetailsCommandHandler(IOrderRepository orders, IOrderLineRepository lines,
        IServiceableAreaRepository areas, IDeliverySlotRepository slots,
        IDeliveryChargeRuleRepository rules, IUnitOfWork uow)
    { _orders = orders; _lines = lines; _areas = areas; _slots = slots; _rules = rules; _uow = uow; }

    public async Task<Result<OrderResponse>> Handle(SetDeliveryDetailsCommand cmd, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(cmd.OrderId, ct);
        if (order is null) return Result<OrderResponse>.Failure(Errors.NotFound("Order"));
        var r = cmd.Request;

        if (r.FulfilmentType == Domain.Order.HomeDelivery)
        {
            if (string.IsNullOrWhiteSpace(r.Pincode))
                return Result<OrderResponse>.Failure(Errors.Validation("Delivery pincode is required."));
            var pincode = r.Pincode.Trim();
            var serviceable = await _areas.ExistsAsync(a => a.Pincode == pincode && a.IsActive
                && (a.StoreId == null || a.StoreId == order.StoreId), ct);
            if (!serviceable)
                return Result<OrderResponse>.Failure(Errors.Validation(
                    $"Pincode {pincode} is not serviceable for home delivery from this store."));
            if (r.SlotId is null || await _slots.GetByIdAsync(r.SlotId.Value, ct) is null)
                return Result<OrderResponse>.Failure(Errors.Validation(
                    "A valid delivery slot is required for home delivery."));
        }

        var lines = await Orders.OrderLinesHelper.ListAllAsync(_lines, cmd.OrderId, ct);
        var goods = lines.Sum(l => l.LineTotal);
        var (charge, codFee) = (0m, 0m);
        if (r.ChargeRuleId.HasValue)
        {
            var rule = await _rules.GetByIdAsync(r.ChargeRuleId.Value, ct);
            if (rule is null || !rule.IsActive)
                return Result<OrderResponse>.Failure(Errors.Validation("Delivery charge rule not found or inactive."));
            (charge, codFee) = rule.Quote(goods, r.DistanceKm,
                r.PaymentMode == Domain.Order.Cod, r.SlotSurchargeApplies);
        }
        else if (r.FulfilmentType == Domain.Order.HomeDelivery)
        {
            // Fail-closed: home delivery without a charge rule would silently
            // bill ₹0 delivery. A rule with flat 0 is the explicit free path.
            return Result<OrderResponse>.Failure(Errors.Validation(
                "A delivery charge rule is required for home delivery (use a ₹0 rule for free delivery)."));
        }

        var set = order.SetDeliveryDetails(r.FulfilmentType, r.PaymentMode, r.SourceType,
            r.Name, r.Phone, r.Address, r.City, r.Pincode, r.Latitude, r.Longitude,
            r.SlotId, charge, codFee, r.PromiseDate);
        if (set.IsFailure) return Result<OrderResponse>.Failure(set.Error!);
        var recalculated = order.Recalculate(lines);
        if (recalculated.IsFailure) return Result<OrderResponse>.Failure(recalculated.Error!);
        await _uow.SaveChangesAsync(ct);
        return Result<OrderResponse>.Success(OrderResponse.From(order));
    }
}
