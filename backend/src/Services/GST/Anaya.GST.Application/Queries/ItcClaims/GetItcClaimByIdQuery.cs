using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.ItcClaims;

public sealed record GetItcClaimByIdQuery(Guid ItcClaimId)
    : IQuery<ItcClaimResponse>;

public sealed class GetItcClaimByIdQueryValidator
    : AbstractValidator<GetItcClaimByIdQuery>
{
    public GetItcClaimByIdQueryValidator()
    {
        RuleFor(x => x.ItcClaimId).NotEmpty();
    }
}

public sealed class GetItcClaimByIdQueryHandler
    : IRequestHandler<GetItcClaimByIdQuery, Result<ItcClaimResponse>>
{
    private readonly IItcClaimRepository _claims;

    public GetItcClaimByIdQueryHandler(IItcClaimRepository claims)
    {
        _claims = claims;
    }

    public async Task<Result<ItcClaimResponse>> Handle(GetItcClaimByIdQuery query,
        CancellationToken ct)
    {
        var claim = await _claims.GetByIdAsync(query.ItcClaimId, ct);
        if (claim is null)
        {
            return Result<ItcClaimResponse>.Failure(Errors.NotFound("ItcClaim"));
        }

        return Result<ItcClaimResponse>.Success(ItcClaimResponse.From(claim));
    }
}
