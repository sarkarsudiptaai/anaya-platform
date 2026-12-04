using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Commands.Brands;

/// <summary>Creates a brand. No outbox event (no Brand event exists).</summary>
public sealed record CreateBrandCommand(CreateBrandRequest Request) : ICommand<BrandResponse>;

public sealed class CreateBrandCommandValidator : AbstractValidator<CreateBrandCommand>
{
    public CreateBrandCommandValidator()
    {
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class CreateBrandCommandHandler : IRequestHandler<CreateBrandCommand, Result<BrandResponse>>
{
    private readonly IBrandRepository _brands;
    private readonly IUnitOfWork _uow;

    public CreateBrandCommandHandler(IBrandRepository brands, IUnitOfWork uow)
    {
        _brands = brands;
        _uow = uow;
    }

    public async Task<Result<BrandResponse>> Handle(CreateBrandCommand cmd, CancellationToken ct)
    {
        var created = Domain.Brand.Create(cmd.Request.Name);
        if (created.IsFailure)
        {
            return Result<BrandResponse>.Failure(created.Error!);
        }

        if (await _brands.ExistsAsync(b => b.Name == cmd.Request.Name, ct))
        {
            return Result<BrandResponse>.Failure(Errors.Conflict($"Brand '{cmd.Request.Name}' already exists."));
        }

        var brand = created.Value!;
        _brands.Add(brand);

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
