using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Commands.Categories;

/// <summary>Updates a category's name and parent. No outbox event.</summary>
public sealed record UpdateCategoryCommand(Guid CategoryId, UpdateCategoryRequest Request)
    : ICommand<CategoryResponse>;

public sealed class UpdateCategoryCommandValidator : AbstractValidator<UpdateCategoryCommand>
{
    public UpdateCategoryCommandValidator()
    {
        RuleFor(x => x.CategoryId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class UpdateCategoryCommandHandler : IRequestHandler<UpdateCategoryCommand, Result<CategoryResponse>>
{
    private readonly ICategoryRepository _categories;
    private readonly IUnitOfWork _uow;

    public UpdateCategoryCommandHandler(ICategoryRepository categories, IUnitOfWork uow)
    {
        _categories = categories;
        _uow = uow;
    }

    public async Task<Result<CategoryResponse>> Handle(UpdateCategoryCommand cmd, CancellationToken ct)
    {
        var category = await _categories.GetByIdAsync(cmd.CategoryId, ct);
        if (category is null)
        {
            return Result<CategoryResponse>.Failure(Errors.NotFound($"Category {cmd.CategoryId} was not found."));
        }

        if (cmd.Request.ParentId.HasValue)
        {
            if (cmd.Request.ParentId.Value == cmd.CategoryId)
            {
                return Result<CategoryResponse>.Failure(Errors.Validation("A category cannot be its own parent."));
            }

            if (!await _categories.ExistsAsync(c => c.Id == cmd.Request.ParentId.Value, ct))
            {
                return Result<CategoryResponse>.Failure(Errors.Validation("Parent category does not exist."));
            }
        }

        var updated = category.Update(cmd.Request.Name, cmd.Request.ParentId);
        if (updated.IsFailure)
        {
            return Result<CategoryResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<CategoryResponse>.Success(CategoryResponse.From(category));
    }
}
