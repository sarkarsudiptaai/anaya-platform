using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Commands.HsnMasters;

/// <summary>Creates an HSN master row and emits CatalogHsnMasterCreated
/// (Slice 5) so the POS master pack carries HSN + GST rate to offline tills.</summary>
public sealed record CreateHsnMasterCommand(CreateHsnMasterRequest Request) : ICommand<HsnMasterResponse>;

public sealed class CreateHsnMasterCommandValidator : AbstractValidator<CreateHsnMasterCommand>
{
    public CreateHsnMasterCommandValidator()
    {
        RuleFor(x => x.Request.HsnCode).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Description).MaximumLength(500).When(x => x.Request.Description is not null);
        RuleFor(x => x.Request.GstRate).GreaterThanOrEqualTo(0).When(x => x.Request.GstRate.HasValue);
    }
}

public sealed class CreateHsnMasterCommandHandler : IRequestHandler<CreateHsnMasterCommand, Result<HsnMasterResponse>>
{
    private readonly IHsnMasterRepository _hsnMasters;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter? _outbox;
    private readonly ITenantProvider? _tenant;

    public CreateHsnMasterCommandHandler(IHsnMasterRepository hsnMasters, IUnitOfWork uow,
        IOutboxWriter? outbox = null, ITenantProvider? tenant = null)
    {
        _hsnMasters = hsnMasters;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<HsnMasterResponse>> Handle(CreateHsnMasterCommand cmd, CancellationToken ct)
    {
        var created = Domain.HsnMaster.Create(cmd.Request.HsnCode, cmd.Request.Description, cmd.Request.GstRate);
        if (created.IsFailure)
        {
            return Result<HsnMasterResponse>.Failure(created.Error!);
        }

        // DDL: hsn_code is UNIQUE across all tenants, not per tenant.
        if (await _hsnMasters.ExistsAsync(h => h.HsnCode == cmd.Request.HsnCode, ct))
        {
            return Result<HsnMasterResponse>.Failure(
                Errors.Conflict($"HSN code '{cmd.Request.HsnCode}' already exists."));
        }

        var hsn = created.Value!;
        _hsnMasters.Add(hsn);
        if (_outbox is not null && _tenant is not null)
        {
            await _outbox.AddAsync("HsnMaster", hsn.Id,
                nameof(CatalogHsnMasterCreated),
                new CatalogHsnMasterCreated(_tenant.TenantId, hsn.Id,
                    hsn.HsnCode, hsn.Description, hsn.GstRate,
                    DateTimeOffset.UtcNow), ct);
        }

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<HsnMasterResponse>.Failure(
                Errors.Conflict($"HSN code '{cmd.Request.HsnCode}' already exists."));
        }

        return Result<HsnMasterResponse>.Success(HsnMasterResponse.From(hsn));
    }
}
