using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.GstFilings;

public sealed record GetGstFilingByIdQuery(Guid GstFilingId)
    : IQuery<GstFilingResponse>;

public sealed class GetGstFilingByIdQueryValidator
    : AbstractValidator<GetGstFilingByIdQuery>
{
    public GetGstFilingByIdQueryValidator()
    {
        RuleFor(x => x.GstFilingId).NotEmpty();
    }
}

public sealed class GetGstFilingByIdQueryHandler
    : IRequestHandler<GetGstFilingByIdQuery, Result<GstFilingResponse>>
{
    private readonly IGstFilingRepository _filings;

    public GetGstFilingByIdQueryHandler(IGstFilingRepository filings)
    {
        _filings = filings;
    }

    public async Task<Result<GstFilingResponse>> Handle(GetGstFilingByIdQuery query,
        CancellationToken ct)
    {
        var filing = await _filings.GetByIdAsync(query.GstFilingId, ct);
        if (filing is null)
        {
            return Result<GstFilingResponse>.Failure(Errors.NotFound("GstFiling"));
        }

        return Result<GstFilingResponse>.Success(GstFilingResponse.From(filing));
    }
}
