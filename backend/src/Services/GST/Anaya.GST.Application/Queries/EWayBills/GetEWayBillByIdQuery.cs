using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.EWayBills;

public sealed record GetEWayBillByIdQuery(Guid EWayBillId)
    : IQuery<EWayBillResponse>;

public sealed class GetEWayBillByIdQueryValidator
    : AbstractValidator<GetEWayBillByIdQuery>
{
    public GetEWayBillByIdQueryValidator()
    {
        RuleFor(x => x.EWayBillId).NotEmpty();
    }
}

public sealed class GetEWayBillByIdQueryHandler
    : IRequestHandler<GetEWayBillByIdQuery, Result<EWayBillResponse>>
{
    private readonly IEWayBillRepository _bills;

    public GetEWayBillByIdQueryHandler(IEWayBillRepository bills)
    {
        _bills = bills;
    }

    public async Task<Result<EWayBillResponse>> Handle(GetEWayBillByIdQuery query,
        CancellationToken ct)
    {
        var bill = await _bills.GetByIdAsync(query.EWayBillId, ct);
        if (bill is null)
        {
            return Result<EWayBillResponse>.Failure(Errors.NotFound("EWayBill"));
        }

        return Result<EWayBillResponse>.Success(EWayBillResponse.From(bill));
    }
}
