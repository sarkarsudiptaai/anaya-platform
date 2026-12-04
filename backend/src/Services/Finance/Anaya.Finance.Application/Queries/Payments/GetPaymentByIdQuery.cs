using Anaya.Finance.Application.Cqrs;
using Anaya.Finance.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Finance.Application.Queries.Payments;

public sealed record GetPaymentByIdQuery(Guid PaymentId) : IQuery<PaymentResponse>;

public sealed class GetPaymentByIdQueryValidator : AbstractValidator<GetPaymentByIdQuery>
{
    public GetPaymentByIdQueryValidator()
    {
        RuleFor(x => x.PaymentId).NotEmpty();
    }
}

public sealed class GetPaymentByIdQueryHandler
    : IRequestHandler<GetPaymentByIdQuery, Result<PaymentResponse>>
{
    private readonly IPaymentRepository _payments;

    public GetPaymentByIdQueryHandler(IPaymentRepository payments)
    {
        _payments = payments;
    }

    public async Task<Result<PaymentResponse>> Handle(GetPaymentByIdQuery query,
        CancellationToken ct)
    {
        var payment = await _payments.GetByIdAsync(query.PaymentId, ct);
        if (payment is null)
        {
            return Result<PaymentResponse>.Failure(Errors.NotFound("Payment"));
        }

        return Result<PaymentResponse>.Success(PaymentResponse.From(payment));
    }
}
