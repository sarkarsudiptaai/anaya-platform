using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.SubcontractOrders;

/// <summary>One subcontract order by id.</summary>
public sealed record GetSubcontractOrderByIdQuery(Guid SubcontractOrderId) : IQuery<SubcontractOrderResponse>;

public sealed class GetSubcontractOrderByIdQueryValidator : AbstractValidator<GetSubcontractOrderByIdQuery>
{
    public GetSubcontractOrderByIdQueryValidator()
    {
        RuleFor(x => x.SubcontractOrderId).NotEmpty();
    }
}

public sealed class GetSubcontractOrderByIdQueryHandler : IRequestHandler<GetSubcontractOrderByIdQuery, Result<SubcontractOrderResponse>>
{
    private readonly ISubcontractOrderRepository _orders;

    public GetSubcontractOrderByIdQueryHandler(ISubcontractOrderRepository orders)
    {
        _orders = orders;
    }

    public async Task<Result<SubcontractOrderResponse>> Handle(GetSubcontractOrderByIdQuery query, CancellationToken ct)
    {
        var order = await _orders.GetByIdAsync(query.SubcontractOrderId, ct);
        if (order is null)
        {
            return Result<SubcontractOrderResponse>.Failure(Errors.NotFound($"Subcontract order {query.SubcontractOrderId} was not found."));
        }

        return Result<SubcontractOrderResponse>.Success(SubcontractOrderResponse.From(order));
    }
}
