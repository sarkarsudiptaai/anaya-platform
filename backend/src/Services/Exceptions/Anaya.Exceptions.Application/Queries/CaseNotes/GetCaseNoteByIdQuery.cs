using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Queries.CaseNotes;

public sealed record GetCaseNoteByIdQuery(Guid CaseNoteId)
    : IQuery<CaseNoteResponse>;

public sealed class GetCaseNoteByIdQueryValidator
    : AbstractValidator<GetCaseNoteByIdQuery>
{
    public GetCaseNoteByIdQueryValidator()
    {
        RuleFor(x => x.CaseNoteId).NotEmpty();
    }
}

public sealed class GetCaseNoteByIdQueryHandler
    : IRequestHandler<GetCaseNoteByIdQuery, Result<CaseNoteResponse>>
{
    private readonly ICaseNoteRepository _notes;

    public GetCaseNoteByIdQueryHandler(ICaseNoteRepository notes)
    {
        _notes = notes;
    }

    public async Task<Result<CaseNoteResponse>> Handle(
        GetCaseNoteByIdQuery query, CancellationToken ct)
    {
        var note = await _notes.GetByIdAsync(query.CaseNoteId, ct);
        if (note is null)
        {
            return Result<CaseNoteResponse>.Failure(Errors.NotFound("CaseNote"));
        }

        return Result<CaseNoteResponse>.Success(CaseNoteResponse.From(note));
    }
}
