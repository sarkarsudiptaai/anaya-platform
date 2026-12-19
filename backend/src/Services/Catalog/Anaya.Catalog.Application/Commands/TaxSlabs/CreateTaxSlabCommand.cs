using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Commands.TaxSlabs;

/// <summary>Creates a tax slab. Outbox CatalogTaxSlabCreated (S-E3.5 pack propagation).</summary>
public sealed record CreateTaxSlabCommand(CreateTaxSlabRequest Request) : ICommand<TaxSlabResponse>;

public sealed class CreateTaxSlabCommandValidator : AbstractValidator<CreateTaxSlabCommand>
{
    public CreateTaxSlabCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.CgstRate).GreaterThanOrEqualTo(0).When(x => x.Request.CgstRate.HasValue);
        RuleFor(x => x.Request.SgstRate).GreaterThanOrEqualTo(0).When(x => x.Request.SgstRate.HasValue);
        RuleFor(x => x.Request.IgstRate).GreaterThanOrEqualTo(0).When(x => x.Request.IgstRate.HasValue);
        RuleFor(x => x.Request.EffectiveTo).GreaterThanOrEqualTo(x => x.Request.EffectiveFrom)
            .When(x => x.Request.EffectiveFrom.HasValue && x.Request.EffectiveTo.HasValue)
            .WithMessage("EffectiveTo cannot be before EffectiveFrom.");
    }
}

public sealed class CreateTaxSlabCommandHandler : IRequestHandler<CreateTaxSlabCommand, Result<TaxSlabResponse>>
{
    private readonly ITaxSlabRepository _taxSlabs;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter? _outbox;
    private readonly ITenantProvider? _tenant;

    public CreateTaxSlabCommandHandler(ITaxSlabRepository taxSlabs, IUnitOfWork uow,
        IOutboxWriter? outbox = null, ITenantProvider? tenant = null)
    {
        _taxSlabs = taxSlabs;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<TaxSlabResponse>> Handle(CreateTaxSlabCommand cmd, CancellationToken ct)
    {
        var created = Domain.TaxSlab.Create(cmd.Request.Code, cmd.Request.CgstRate, cmd.Request.SgstRate,
            cmd.Request.IgstRate, cmd.Request.EffectiveFrom, cmd.Request.EffectiveTo);
        if (created.IsFailure)
        {
            return Result<TaxSlabResponse>.Failure(created.Error!);
        }

        if (await _taxSlabs.ExistsAsync(
                t => t.Code == cmd.Request.Code && t.EffectiveFrom == cmd.Request.EffectiveFrom, ct))
        {
            return Result<TaxSlabResponse>.Failure(
                Errors.Conflict($"Tax slab '{cmd.Request.Code}' already exists for that effective date."));
        }

        var slab = created.Value!;
        _taxSlabs.Add(slab);
        if (_outbox is not null && _tenant is not null)
            await _outbox.AddAsync("TaxSlab", slab.Id, nameof(CatalogTaxSlabCreated),
                new CatalogTaxSlabCreated(_tenant.TenantId, slab.Id, slab.Code,
                    slab.CgstRate, slab.SgstRate, slab.IgstRate, slab.EffectiveFrom,
                    slab.EffectiveTo, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<TaxSlabResponse>.Failure(
                Errors.Conflict($"Tax slab '{cmd.Request.Code}' already exists for that effective date."));
        }

        return Result<TaxSlabResponse>.Success(TaxSlabResponse.From(slab));
    }
}
