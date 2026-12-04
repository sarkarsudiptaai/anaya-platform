using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Catalog.Application.Commands.Categories;

/// <summary>Creates a category. Outbox <c>CatalogCategoryCreated</c> with the real Id (assigned in the domain ctor).</summary>
public sealed record CreateCategoryCommand(CreateCategoryRequest Request) : ICommand<CategoryResponse>;

public sealed class CreateCategoryCommandValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class CreateCategoryCommandHandler : IRequestHandler<CreateCategoryCommand, Result<CategoryResponse>>
{
    private readonly ICategoryRepository _categories;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateCategoryCommandHandler(ICategoryRepository categories, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _categories = categories;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CategoryResponse>> Handle(CreateCategoryCommand cmd, CancellationToken ct)
    {
        var created = Domain.Category.Create(cmd.Request.Code, cmd.Request.Name, cmd.Request.ParentId);
        if (created.IsFailure)
        {
            return Result<CategoryResponse>.Failure(created.Error!);
        }

        if (cmd.Request.ParentId.HasValue &&
            !await _categories.ExistsAsync(c => c.Id == cmd.Request.ParentId.Value, ct))
        {
            return Result<CategoryResponse>.Failure(Errors.Validation("Parent category does not exist."));
        }

        if (await _categories.ExistsAsync(c => c.Code == cmd.Request.Code, ct))
        {
            return Result<CategoryResponse>.Failure(Errors.Conflict($"Category code '{cmd.Request.Code}' already exists."));
        }

        var category = created.Value!;
        _categories.Add(category);
        await _outbox.AddAsync("Category", category.Id, nameof(CatalogCategoryCreated),
            new CatalogCategoryCreated(_tenant.TenantId, category.Id, category.Code, category.Name, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<CategoryResponse>.Failure(Errors.Conflict($"Category code '{cmd.Request.Code}' already exists."));
        }

        return Result<CategoryResponse>.Success(CategoryResponse.From(category));
    }
}
