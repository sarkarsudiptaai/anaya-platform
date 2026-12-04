using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Commands.Brands;

/// <summary>Updates a brand's name. No outbox event.</summary>
public sealed record UpdateBrandCommand(Guid BrandId, UpdateBrandRequest Request) : ICommand<BrandResponse>;

public sealed class UpdateBrandCommandValidator : AbstractValidator<UpdateBrandCommand>
{
    public UpdateBrandCommandValidator()
    {
        RuleFor(x => x.BrandId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class UpdateBrandCommandHandler : IRequestHandler<UpdateBrandCommand, Result<BrandResponse>>
{
    private readonly IBrandRepository _brands;
    private readonly IUnitOfWork _uow;

    public UpdateBrandCommandHandler(IBrandRepository brands, IUnitOfWork uow)
    {
        _brands = brands;
        _uow = uow;
    }

    public async Task<Result<BrandResponse>> Handle(UpdateBrandCommand cmd, CancellationToken ct)
    {
        var brand = await _brands.GetByIdAsync(cmd.BrandId, ct);
        if (brand is null)
        {
            return Result<BrandResponse>.Failure(Errors.NotFound($"Brand {cmd.BrandId} was not found."));
        }

        var updated = brand.Update(cmd.Request.Name);
        if (updated.IsFailure)
        {
            return Result<BrandResponse>.Failure(updated.Error!);
        }

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<BrandResponse>.Failure(Errors.Conflict($"Brand '{cmd.Request.Name}' already exists."));
        }

        return Result<BrandResponse>.Success(BrandResponse.From(brand));
    }
}
