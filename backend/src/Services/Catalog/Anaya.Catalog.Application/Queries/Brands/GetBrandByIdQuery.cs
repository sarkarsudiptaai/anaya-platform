using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Catalog.Application.Queries.Brands;

public sealed record GetBrandByIdQuery(Guid BrandId) : IQuery<BrandResponse>;

public sealed class GetBrandByIdQueryValidator : AbstractValidator<GetBrandByIdQuery>
{
    public GetBrandByIdQueryValidator()
    {
        RuleFor(x => x.BrandId).NotEmpty();
    }
}

public sealed class GetBrandByIdQueryHandler : IRequestHandler<GetBrandByIdQuery, Result<BrandResponse>>
{
    private readonly IBrandRepository _brands;

    public GetBrandByIdQueryHandler(IBrandRepository brands)
    {
        _brands = brands;
    }

    public async Task<Result<BrandResponse>> Handle(GetBrandByIdQuery query, CancellationToken ct)
    {
        var brand = await _brands.GetByIdAsync(query.BrandId, ct);
        return brand is null
            ? Result<BrandResponse>.Failure(Errors.NotFound($"Brand {query.BrandId} was not found."))
            : Result<BrandResponse>.Success(BrandResponse.From(brand));
    }
}
