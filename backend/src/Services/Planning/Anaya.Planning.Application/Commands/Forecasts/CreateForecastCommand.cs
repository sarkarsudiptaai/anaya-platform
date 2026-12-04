using Anaya.Planning.Application.Cqrs;
using Anaya.Planning.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Planning.Application.Commands.Forecasts;

/// <summary>
/// Records a forecast quantity for one SKU at one store for one period.
/// One forecast per (SKU, store, period) per tenant — a duplicate returns
/// 409. No forecasting model is invented: the caller states the quantity.
/// Emits <c>ForecastRecorded</c>.
/// </summary>
public sealed record CreateForecastCommand(CreateForecastRequest Request)
    : ICommand<ForecastResponse>;

public sealed class CreateForecastCommandValidator : AbstractValidator<CreateForecastCommand>
{
    public CreateForecastCommandValidator()
    {
        RuleFor(x => x.Request.SkuId).NotEmpty();
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.Period).NotEmpty().MaximumLength(32);
        RuleFor(x => x.Request.ForecastQty).GreaterThanOrEqualTo(0);
    }
}

public sealed class CreateForecastCommandHandler
    : IRequestHandler<CreateForecastCommand, Result<ForecastResponse>>
{
    private readonly IForecastRepository _forecasts;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateForecastCommandHandler(IForecastRepository forecasts, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _forecasts = forecasts;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ForecastResponse>> Handle(CreateForecastCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _forecasts.ExistsAsync(f => f.SkuId == request.SkuId
            && f.StoreId == request.StoreId && f.Period == request.Period, ct))
        {
            return Result<ForecastResponse>.Failure(Errors.Conflict(
                $"A forecast for this SKU, store and period already exists."));
        }

        var created = Domain.Forecast.Create(request.SkuId, request.StoreId,
            request.Period, request.ForecastQty);
        if (created.IsFailure)
        {
            return Result<ForecastResponse>.Failure(created.Error!);
        }

        var forecast = created.Value!;
        _forecasts.Add(forecast);

        await _outbox.AddAsync("Forecast", forecast.Id, nameof(ForecastRecorded),
            new ForecastRecorded(_tenant.TenantId, forecast.Id, forecast.SkuId,
                forecast.StoreId, forecast.Period, forecast.ForecastQty,
                DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<ForecastResponse>.Failure(Errors.Conflict(
                $"A forecast for this SKU, store and period already exists."));
        }

        return Result<ForecastResponse>.Success(ForecastResponse.From(forecast));
    }
}
