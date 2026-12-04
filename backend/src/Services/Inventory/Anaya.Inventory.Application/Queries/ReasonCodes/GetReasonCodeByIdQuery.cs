using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Queries.ReasonCodes;

public sealed record GetReasonCodeByIdQuery(Guid ReasonCodeId) : IQuery<ReasonCodeResponse>;

public sealed class GetReasonCodeByIdQueryValidator : AbstractValidator<GetReasonCodeByIdQuery>
{
    public GetReasonCodeByIdQueryValidator()
    {
        RuleFor(x => x.ReasonCodeId).NotEmpty();
    }
}

public sealed class GetReasonCodeByIdQueryHandler : IRequestHandler<GetReasonCodeByIdQuery, Result<ReasonCodeResponse>>
{
    private readonly IReasonCodeRepository _reasonCodes;

    public GetReasonCodeByIdQueryHandler(IReasonCodeRepository reasonCodes)
    {
        _reasonCodes = reasonCodes;
    }

    public async Task<Result<ReasonCodeResponse>> Handle(GetReasonCodeByIdQuery query, CancellationToken ct)
    {
        var reasonCode = await _reasonCodes.GetByIdAsync(query.ReasonCodeId, ct);
        if (reasonCode is null)
        {
            return Result<ReasonCodeResponse>.Failure(Errors.NotFound("ReasonCode"));
        }

        return Result<ReasonCodeResponse>.Success(ReasonCodeResponse.From(reasonCode));
    }
}
