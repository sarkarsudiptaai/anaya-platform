using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.Payables;

public sealed record GetPayableByIdQuery(Guid PayableId) : IQuery<PayableResponse>;

public sealed class GetPayableByIdQueryValidator : AbstractValidator<GetPayableByIdQuery>
{
    public GetPayableByIdQueryValidator()
    {
        RuleFor(x => x.PayableId).NotEmpty();
    }
}

public sealed class GetPayableByIdQueryHandler
    : IRequestHandler<GetPayableByIdQuery, Result<PayableResponse>>
{
    private readonly IPayableRepository _payables;

    public GetPayableByIdQueryHandler(IPayableRepository payables)
    {
        _payables = payables;
    }

    public async Task<Result<PayableResponse>> Handle(GetPayableByIdQuery query,
        CancellationToken ct)
    {
        var payable = await _payables.GetByIdAsync(query.PayableId, ct);
        if (payable is null)
        {
            return Result<PayableResponse>.Failure(Errors.NotFound("Payable"));
        }

        return Result<PayableResponse>.Success(PayableResponse.From(payable));
    }
}
