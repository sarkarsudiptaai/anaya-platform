using Anaya.GST.Application.Cqrs;
using Anaya.GST.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.GST.Application.Queries.GstLedgerEntries;

public sealed record GetGstLedgerEntryByIdQuery(Guid GstLedgerEntryId)
    : IQuery<GstLedgerEntryResponse>;

public sealed class GetGstLedgerEntryByIdQueryValidator
    : AbstractValidator<GetGstLedgerEntryByIdQuery>
{
    public GetGstLedgerEntryByIdQueryValidator()
    {
        RuleFor(x => x.GstLedgerEntryId).NotEmpty();
    }
}

public sealed class GetGstLedgerEntryByIdQueryHandler
    : IRequestHandler<GetGstLedgerEntryByIdQuery, Result<GstLedgerEntryResponse>>
{
    private readonly IGstLedgerEntryRepository _entries;

    public GetGstLedgerEntryByIdQueryHandler(IGstLedgerEntryRepository entries)
    {
        _entries = entries;
    }

    public async Task<Result<GstLedgerEntryResponse>> Handle(
        GetGstLedgerEntryByIdQuery query, CancellationToken ct)
    {
        var entry = await _entries.GetByIdAsync(query.GstLedgerEntryId, ct);
        if (entry is null)
        {
            return Result<GstLedgerEntryResponse>.Failure(Errors.NotFound("GstLedgerEntry"));
        }

        return Result<GstLedgerEntryResponse>.Success(GstLedgerEntryResponse.From(entry));
    }
}
