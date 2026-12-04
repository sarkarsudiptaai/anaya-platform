using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.ByProducts;

/// <summary>One by-product record by id.</summary>
public sealed record GetByProductByIdQuery(Guid ByProductId) : IQuery<ByProductResponse>;

public sealed class GetByProductByIdQueryValidator : AbstractValidator<GetByProductByIdQuery>
{
    public GetByProductByIdQueryValidator()
    {
        RuleFor(x => x.ByProductId).NotEmpty();
    }
}

public sealed class GetByProductByIdQueryHandler : IRequestHandler<GetByProductByIdQuery, Result<ByProductResponse>>
{
    private readonly IByProductRepository _byProducts;

    public GetByProductByIdQueryHandler(IByProductRepository byProducts)
    {
        _byProducts = byProducts;
    }

    public async Task<Result<ByProductResponse>> Handle(GetByProductByIdQuery query, CancellationToken ct)
    {
        var byProduct = await _byProducts.GetByIdAsync(query.ByProductId, ct);
        if (byProduct is null)
        {
            return Result<ByProductResponse>.Failure(Errors.NotFound($"By-product {query.ByProductId} was not found."));
        }

        return Result<ByProductResponse>.Success(ByProductResponse.From(byProduct));
    }
}
