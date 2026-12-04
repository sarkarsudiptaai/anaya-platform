using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Commands.Uoms;

/// <summary>Creates a UoM. Outbox <c>CatalogUomCreated</c> with the real Id (assigned in the domain ctor).</summary>
public sealed record CreateUomCommand(CreateUomRequest Request) : ICommand<UomResponse>;

public sealed class CreateUomCommandValidator : AbstractValidator<CreateUomCommand>
{
    public CreateUomCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.ConversionFactor).GreaterThan(0)
            .When(x => x.Request.BaseUomId.HasValue && x.Request.ConversionFactor is not null)
            .WithMessage("Conversion factor must be greater than zero when a base UoM is given.");
    }
}

public sealed class CreateUomCommandHandler : IRequestHandler<CreateUomCommand, Result<UomResponse>>
{
    private readonly IUomRepository _uoms;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateUomCommandHandler(IUomRepository uoms, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _uoms = uoms;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<UomResponse>> Handle(CreateUomCommand cmd, CancellationToken ct)
    {
        var created = Domain.Uom.Create(cmd.Request.Code, cmd.Request.Name, cmd.Request.IsBase,
            cmd.Request.BaseUomId, cmd.Request.ConversionFactor);
        if (created.IsFailure)
        {
            return Result<UomResponse>.Failure(created.Error!);
        }

        if (cmd.Request.BaseUomId.HasValue &&
            !await _uoms.ExistsAsync(u => u.Id == cmd.Request.BaseUomId.Value, ct))
        {
            return Result<UomResponse>.Failure(Errors.Validation("Base UoM does not exist."));
        }

        if (await _uoms.ExistsAsync(u => u.Code == cmd.Request.Code, ct))
        {
            return Result<UomResponse>.Failure(Errors.Conflict($"UoM code '{cmd.Request.Code}' already exists."));
        }

        var uom = created.Value!;
        _uoms.Add(uom);
        await _outbox.AddAsync("Uom", uom.Id, nameof(CatalogUomCreated),
            new CatalogUomCreated(_tenant.TenantId, uom.Id, uom.Code, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<UomResponse>.Failure(Errors.Conflict($"UoM code '{cmd.Request.Code}' already exists."));
        }

        return Result<UomResponse>.Success(UomResponse.From(uom));
    }
}
