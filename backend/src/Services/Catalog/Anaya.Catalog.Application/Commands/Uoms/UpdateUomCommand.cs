using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Commands.Uoms;

/// <summary>Updates a UoM's name, base flag and conversion. Outbox CatalogUomUpdated (S-E3.5).</summary>
public sealed record UpdateUomCommand(Guid UomId, UpdateUomRequest Request) : ICommand<UomResponse>;

public sealed class UpdateUomCommandValidator : AbstractValidator<UpdateUomCommand>
{
    public UpdateUomCommandValidator()
    {
        RuleFor(x => x.UomId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.ConversionFactor).GreaterThan(0)
            .When(x => x.Request.BaseUomId.HasValue && x.Request.ConversionFactor is not null)
            .WithMessage("Conversion factor must be greater than zero when a base UoM is given.");
    }
}

public sealed class UpdateUomCommandHandler : IRequestHandler<UpdateUomCommand, Result<UomResponse>>
{
    private readonly IUomRepository _uoms;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter? _outbox;
    private readonly ITenantProvider? _tenant;

    public UpdateUomCommandHandler(IUomRepository uoms, IUnitOfWork uow,
        IOutboxWriter? outbox = null, ITenantProvider? tenant = null)
    {
        _uoms = uoms;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<UomResponse>> Handle(UpdateUomCommand cmd, CancellationToken ct)
    {
        var uom = await _uoms.GetByIdAsync(cmd.UomId, ct);
        if (uom is null)
        {
            return Result<UomResponse>.Failure(Errors.NotFound($"UoM {cmd.UomId} was not found."));
        }

        if (cmd.Request.BaseUomId.HasValue)
        {
            if (cmd.Request.BaseUomId.Value == cmd.UomId)
            {
                return Result<UomResponse>.Failure(Errors.Validation("A UoM cannot be its own base UoM."));
            }

            if (!await _uoms.ExistsAsync(u => u.Id == cmd.Request.BaseUomId.Value, ct))
            {
                return Result<UomResponse>.Failure(Errors.Validation("Base UoM does not exist."));
            }
        }

        var updated = uom.Update(cmd.Request.Name, cmd.Request.IsBase, cmd.Request.BaseUomId,
            cmd.Request.ConversionFactor);
        if (updated.IsFailure)
        {
            return Result<UomResponse>.Failure(updated.Error!);
        }

        if (_outbox is not null && _tenant is not null)
            await _outbox.AddAsync("Uom", uom.Id, nameof(CatalogUomUpdated),
                new CatalogUomUpdated(_tenant.TenantId, uom.Id, uom.Code,
                    DateTimeOffset.UtcNow, uom.Name), ct);
        await _uow.SaveChangesAsync(ct);
        return Result<UomResponse>.Success(UomResponse.From(uom));
    }
}
