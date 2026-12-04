using Anaya.Production.Application.Cqrs;
using Anaya.Production.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Production.Application.Queries.ScrapRecords;

/// <summary>One scrap record by id.</summary>
public sealed record GetScrapRecordByIdQuery(Guid ScrapRecordId) : IQuery<ScrapRecordResponse>;

public sealed class GetScrapRecordByIdQueryValidator : AbstractValidator<GetScrapRecordByIdQuery>
{
    public GetScrapRecordByIdQueryValidator()
    {
        RuleFor(x => x.ScrapRecordId).NotEmpty();
    }
}

public sealed class GetScrapRecordByIdQueryHandler : IRequestHandler<GetScrapRecordByIdQuery, Result<ScrapRecordResponse>>
{
    private readonly IScrapRecordRepository _scrap;

    public GetScrapRecordByIdQueryHandler(IScrapRecordRepository scrap)
    {
        _scrap = scrap;
    }

    public async Task<Result<ScrapRecordResponse>> Handle(GetScrapRecordByIdQuery query, CancellationToken ct)
    {
        var scrap = await _scrap.GetByIdAsync(query.ScrapRecordId, ct);
        if (scrap is null)
        {
            return Result<ScrapRecordResponse>.Failure(Errors.NotFound($"Scrap record {query.ScrapRecordId} was not found."));
        }

        return Result<ScrapRecordResponse>.Success(ScrapRecordResponse.From(scrap));
    }
}
