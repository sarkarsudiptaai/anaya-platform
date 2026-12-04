using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.WorkOrders;

/// <summary>One work order by id.</summary>
public sealed record GetWorkOrderByIdQuery(Guid WorkOrderId) : IQuery<WorkOrderResponse>;

public sealed class GetWorkOrderByIdQueryValidator : AbstractValidator<GetWorkOrderByIdQuery>
{
    public GetWorkOrderByIdQueryValidator()
    {
        RuleFor(x => x.WorkOrderId).NotEmpty();
    }
}

public sealed class GetWorkOrderByIdQueryHandler : IRequestHandler<GetWorkOrderByIdQuery, Result<WorkOrderResponse>>
{
    private readonly IWorkOrderRepository _workOrders;

    public GetWorkOrderByIdQueryHandler(IWorkOrderRepository workOrders)
    {
        _workOrders = workOrders;
    }

    public async Task<Result<WorkOrderResponse>> Handle(GetWorkOrderByIdQuery query, CancellationToken ct)
    {
        var workOrder = await _workOrders.GetByIdAsync(query.WorkOrderId, ct);
        if (workOrder is null)
        {
            return Result<WorkOrderResponse>.Failure(Errors.NotFound($"Work order {query.WorkOrderId} was not found."));
        }

        return Result<WorkOrderResponse>.Success(WorkOrderResponse.From(workOrder));
    }
}
