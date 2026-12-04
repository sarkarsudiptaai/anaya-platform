using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Commands.Categories;

/// <summary>
/// Guarded hard delete: a category with child categories or SKUs cannot be deleted
/// (409 Conflict). No outbox event.
/// </summary>
public sealed record DeleteCategoryCommand(Guid CategoryId) : ICommand;

public sealed class DeleteCategoryCommandValidator : AbstractValidator<DeleteCategoryCommand>
{
    public DeleteCategoryCommandValidator()
    {
        RuleFor(x => x.CategoryId).NotEmpty();
    }
}

public sealed class DeleteCategoryCommandHandler : IRequestHandler<DeleteCategoryCommand, Result>
{
    private readonly ICategoryRepository _categories;
    private readonly ISkuRepository _skus;
    private readonly IUnitOfWork _uow;

    public DeleteCategoryCommandHandler(ICategoryRepository categories, ISkuRepository skus, IUnitOfWork uow)
    {
        _categories = categories;
        _skus = skus;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteCategoryCommand cmd, CancellationToken ct)
    {
        var category = await _categories.GetByIdAsync(cmd.CategoryId, ct);
        if (category is null)
        {
            return Result.Failure(Errors.NotFound($"Category {cmd.CategoryId} was not found."));
        }

        if (await _categories.ExistsAsync(c => c.ParentId == cmd.CategoryId, ct))
        {
            return Result.Failure(Errors.Conflict("Category has child categories and cannot be deleted."));
        }

        if (await _skus.ExistsAsync(s => s.CategoryId == cmd.CategoryId, ct))
        {
            return Result.Failure(Errors.Conflict("Category is used by one or more SKUs and cannot be deleted."));
        }

        _categories.Remove(category);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
