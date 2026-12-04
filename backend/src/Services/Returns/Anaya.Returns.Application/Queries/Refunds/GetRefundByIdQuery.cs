using Anaya.Shared.Kernel;
using Anaya.Returns.Application.Cqrs;
using Anaya.Returns.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Returns.Application.Queries.Refunds;

/// <summary>One refund by id.</summary>
public sealed record GetRefundByIdQuery(Guid RefundId) : IQuery<RefundResponse>;

public sealed class GetRefundByIdQueryValidator : AbstractValidator<GetRefundByIdQuery>
{
    public GetRefundByIdQueryValidator()
    {
        RuleFor(x => x.RefundId).NotEmpty();
    }
}

public sealed class GetRefundByIdQueryHandler
    : IRequestHandler<GetRefundByIdQuery, Result<RefundResponse>>
{
    private readonly IRefundRepository _refunds;

    public GetRefundByIdQueryHandler(IRefundRepository refunds)
    {
        _refunds = refunds;
    }

    public async Task<Result<RefundResponse>> Handle(GetRefundByIdQuery query,
        CancellationToken ct)
    {
        var refund = await _refunds.GetByIdAsync(query.RefundId, ct);
        if (refund is null)
        {
            return Result<RefundResponse>.Failure(Errors.NotFound("Refund"));
        }

        return Result<RefundResponse>.Success(RefundResponse.From(refund));
    }
}
