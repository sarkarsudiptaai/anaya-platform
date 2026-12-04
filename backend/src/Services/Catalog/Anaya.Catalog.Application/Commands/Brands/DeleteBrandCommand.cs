using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Commands.Brands;

/// <summary>
/// Guarded hard delete: a brand used by one or more SKUs cannot be deleted
/// (409 Conflict). No outbox event.
/// </summary>
public sealed record DeleteBrandCommand(Guid BrandId) : ICommand;

public sealed class DeleteBrandCommandValidator : AbstractValidator<DeleteBrandCommand>
{
    public DeleteBrandCommandValidator()
    {
        RuleFor(x => x.BrandId).NotEmpty();
    }
}

public sealed class DeleteBrandCommandHandler : IRequestHandler<DeleteBrandCommand, Result>
{
    private readonly IBrandRepository _brands;
    private readonly ISkuRepository _skus;
    private readonly IUnitOfWork _uow;

    public DeleteBrandCommandHandler(IBrandRepository brands, ISkuRepository skus, IUnitOfWork uow)
    {
        _brands = brands;
        _skus = skus;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteBrandCommand cmd, CancellationToken ct)
    {
        var brand = await _brands.GetByIdAsync(cmd.BrandId, ct);
        if (brand is null)
        {
            return Result.Failure(Errors.NotFound($"Brand {cmd.BrandId} was not found."));
        }

        if (await _skus.ExistsAsync(s => s.BrandId == cmd.BrandId, ct))
        {
            return Result.Failure(Errors.Conflict("Brand is used by one or more SKUs and cannot be deleted."));
        }

        _brands.Remove(brand);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
