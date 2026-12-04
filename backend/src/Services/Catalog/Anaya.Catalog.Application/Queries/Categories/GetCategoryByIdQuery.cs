using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Categories;

public sealed record GetCategoryByIdQuery(Guid CategoryId) : IQuery<CategoryResponse>;

public sealed class GetCategoryByIdQueryValidator : AbstractValidator<GetCategoryByIdQuery>
{
    public GetCategoryByIdQueryValidator()
    {
        RuleFor(x => x.CategoryId).NotEmpty();
    }
}

public sealed class GetCategoryByIdQueryHandler : IRequestHandler<GetCategoryByIdQuery, Result<CategoryResponse>>
{
    private readonly ICategoryRepository _categories;

    public GetCategoryByIdQueryHandler(ICategoryRepository categories)
    {
        _categories = categories;
    }

    public async Task<Result<CategoryResponse>> Handle(GetCategoryByIdQuery query, CancellationToken ct)
    {
        var category = await _categories.GetByIdAsync(query.CategoryId, ct);
        return category is null
            ? Result<CategoryResponse>.Failure(Errors.NotFound($"Category {query.CategoryId} was not found."))
            : Result<CategoryResponse>.Success(CategoryResponse.From(category));
    }
}
