using Anaya.Exceptions.Application.Cqrs;
using Anaya.Exceptions.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Exceptions.Application.Commands.CaseNotes;

/// <summary>
/// Appends a note to a case. The author is the person writing it (the JWT
/// sub claim, passed in by the caller). Notes are append-only — never
/// edited, never deleted — and a CLOSED case takes no more notes.
/// Emits <c>CaseNoteAdded</c>.
/// </summary>
public sealed record AddCaseNoteCommand(AddCaseNoteRequest Request)
    : ICommand<CaseNoteResponse>;

public sealed class AddCaseNoteCommandValidator : AbstractValidator<AddCaseNoteCommand>
{
    public AddCaseNoteCommandValidator()
    {
        RuleFor(x => x.Request.CaseId).NotEmpty();
        RuleFor(x => x.Request.Author).NotEmpty();
        RuleFor(x => x.Request.Note).NotEmpty().MaximumLength(4000);
    }
}

public sealed class AddCaseNoteCommandHandler
    : IRequestHandler<AddCaseNoteCommand, Result<CaseNoteResponse>>
{
    private readonly IExceptionCaseRepository _cases;
    private readonly ICaseNoteRepository _notes;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public AddCaseNoteCommandHandler(IExceptionCaseRepository cases,
        ICaseNoteRepository notes, IUnitOfWork uow, IOutboxWriter outbox,
        ITenantProvider tenant)
    {
        _cases = cases;
        _notes = notes;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<CaseNoteResponse>> Handle(AddCaseNoteCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var exceptionCase = await _cases.GetByIdAsync(request.CaseId, ct);
        if (exceptionCase is null)
        {
            return Result<CaseNoteResponse>.Failure(
                Errors.NotFound("ExceptionCase"));
        }

        if (exceptionCase.Status == Domain.ExceptionCase.Closed)
        {
            return Result<CaseNoteResponse>.Failure(Errors.Validation(
                "A CLOSED case takes no more notes."));
        }

        var created = Domain.CaseNote.Create(request.CaseId, request.Author,
            request.Note);
        if (created.IsFailure)
        {
            return Result<CaseNoteResponse>.Failure(created.Error!);
        }

        var note = created.Value!;
        _notes.Add(note);

        await _outbox.AddAsync("CaseNote", note.Id, nameof(CaseNoteAdded),
            new CaseNoteAdded(_tenant.TenantId, note.Id, note.CaseId, note.Author,
                DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<CaseNoteResponse>.Success(CaseNoteResponse.From(note));
    }
}
