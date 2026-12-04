using Anaya.Identity.Application.Cqrs;
using Anaya.Identity.Application.Dtos;
using Anaya.Identity.Application.Repositories;
using Anaya.Identity.Domain;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Identity.Application.Commands.Regions;

/// <summary>Renames a region. The region code never changes.</summary>
public sealed record UpdateRegionCommand(Guid RegionId, string Name) : ICommand<RegionDto>;

public sealed class UpdateRegionCommandValidator : AbstractValidator<UpdateRegionCommand>
{
    public UpdateRegionCommandValidator()
    {
        RuleFor(x => x.RegionId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class UpdateRegionCommandHandler : IRequestHandler<UpdateRegionCommand, Result<RegionDto>>
{
    private readonly IRepository<Region> _regions;
    private readonly IUnitOfWork _uow;

    public UpdateRegionCommandHandler(IRepository<Region> regions, IUnitOfWork uow)
    {
        _regions = regions;
        _uow = uow;
    }

    public async Task<Result<RegionDto>> Handle(UpdateRegionCommand cmd, CancellationToken ct)
    {
        var region = await _regions.GetByIdAsync(cmd.RegionId, ct);
        if (region is null)
        {
            return Result<RegionDto>.Failure(Errors.NotFound($"Region {cmd.RegionId}"));
        }

        var updated = region.Update(cmd.Name);
        if (updated.IsFailure)
        {
            return Result<RegionDto>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<RegionDto>.Success(RegionDto.From(region));
    }
}
