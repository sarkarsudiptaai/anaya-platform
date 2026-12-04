using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Identity.Application.Commands.Regions;

/// <summary>Creates a region under an organisation. Code is unique per tenant.</summary>
public sealed record CreateRegionCommand(Guid OrganisationId, string Code, string Name) : ICommand<RegionDto>;

public sealed class CreateRegionCommandValidator : AbstractValidator<CreateRegionCommand>
{
    public CreateRegionCommandValidator()
    {
        RuleFor(x => x.OrganisationId).NotEmpty();
        RuleFor(x => x.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class CreateRegionCommandHandler : IRequestHandler<CreateRegionCommand, Result<RegionDto>>
{
    private readonly IRepository<Organisation> _organisations;
    private readonly IRepository<Region> _regions;
    private readonly IUnitOfWork _uow;
    private readonly ITenantProvider _tenant;

    public CreateRegionCommandHandler(
        IRepository<Organisation> organisations,
        IRepository<Region> regions,
        IUnitOfWork uow,
        ITenantProvider tenant)
    {
        _organisations = organisations;
        _regions = regions;
        _uow = uow;
        _tenant = tenant;
    }

    public async Task<Result<RegionDto>> Handle(CreateRegionCommand cmd, CancellationToken ct)
    {
        if (await _organisations.GetByIdAsync(cmd.OrganisationId, ct) is null)
        {
            return Result<RegionDto>.Failure(Errors.NotFound($"Organisation {cmd.OrganisationId}"));
        }

        if (await _regions.ExistsAsync(r => r.Code == cmd.Code, ct))
        {
            return Result<RegionDto>.Failure(Errors.Conflict($"Region code '{cmd.Code}' already exists."));
        }

        var created = Region.Create(_tenant.TenantId, cmd.OrganisationId, cmd.Code, cmd.Name);
        if (created.IsFailure)
        {
            return Result<RegionDto>.Failure(created.Error!);
        }

        var region = created.Value!;
        _regions.Add(region);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<RegionDto>.Failure(Errors.Conflict($"Region code '{cmd.Code}' already exists."));
        }

        return Result<RegionDto>.Success(RegionDto.From(region));
    }
}
