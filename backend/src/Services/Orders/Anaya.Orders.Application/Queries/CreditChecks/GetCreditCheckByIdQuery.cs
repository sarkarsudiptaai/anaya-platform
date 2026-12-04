using Anaya.Shared.Kernel;
using Anaya.Orders.Application.Cqrs;
using Anaya.Orders.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Orders.Application.Queries.CreditChecks;

public sealed record GetCreditCheckByIdQuery(Guid CreditCheckId)
    : IQuery<CreditCheckResponse>;

public sealed class GetCreditCheckByIdQueryValidator
    : AbstractValidator<GetCreditCheckByIdQuery>
{
    public GetCreditCheckByIdQueryValidator()
    {
        RuleFor(x => x.CreditCheckId).NotEmpty();
    }
}

public sealed class GetCreditCheckByIdQueryHandler
    : IRequestHandler<GetCreditCheckByIdQuery, Result<CreditCheckResponse>>
{
    private readonly ICreditCheckRepository _checks;

    public GetCreditCheckByIdQueryHandler(ICreditCheckRepository checks)
    {
        _checks = checks;
    }

    public async Task<Result<CreditCheckResponse>> Handle(GetCreditCheckByIdQuery query,
        CancellationToken ct)
    {
        var check = await _checks.GetByIdAsync(query.CreditCheckId, ct);
        if (check is null)
        {
            return Result<CreditCheckResponse>.Failure(Errors.NotFound("CreditCheck"));
        }

        return Result<CreditCheckResponse>.Success(CreditCheckResponse.From(check));
    }
}
