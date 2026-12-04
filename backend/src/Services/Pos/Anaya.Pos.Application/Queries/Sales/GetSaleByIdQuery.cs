using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.Sales;

public sealed record GetSaleByIdQuery(Guid SaleId) : IQuery<SaleResponse>;

public sealed class GetSaleByIdQueryValidator : AbstractValidator<GetSaleByIdQuery>
{
    public GetSaleByIdQueryValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty();
    }
}

public sealed class GetSaleByIdQueryHandler
    : IRequestHandler<GetSaleByIdQuery, Result<SaleResponse>>
{
    private readonly ISaleRepository _sales;

    public GetSaleByIdQueryHandler(ISaleRepository sales)
    {
        _sales = sales;
    }

    public async Task<Result<SaleResponse>> Handle(GetSaleByIdQuery query,
        CancellationToken ct)
    {
        var sale = await _sales.GetByIdAsync(query.SaleId, ct);
        if (sale is null)
        {
            return Result<SaleResponse>.Failure(Errors.NotFound("Sale"));
        }

        return Result<SaleResponse>.Success(SaleResponse.From(sale));
    }
}
