using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Pos.Application.Commands.DaySessions;

/// <summary>
/// Opens a till day. A till can have only one OPEN session — opening a second
/// while one is open returns 409. Emits <c>PosDaySessionOpened</c>: the start
/// of a till day is meaningful downstream (day-end reconciliation, reporting).
/// </summary>
public sealed record OpenDaySessionCommand(OpenDaySessionRequest Request)
    : ICommand<DaySessionResponse>;

public sealed class OpenDaySessionCommandValidator : AbstractValidator<OpenDaySessionCommand>
{
    public OpenDaySessionCommandValidator()
    {
        RuleFor(x => x.Request.StoreId).NotEmpty();
        RuleFor(x => x.Request.TillId).NotEmpty();
        RuleFor(x => x.Request.OpenedBy).NotEmpty();
        RuleFor(x => x.Request.OpeningCash).GreaterThanOrEqualTo(0);
    }
}

public sealed class OpenDaySessionCommandHandler
    : IRequestHandler<OpenDaySessionCommand, Result<DaySessionResponse>>
{
    private readonly IDaySessionRepository _sessions;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public OpenDaySessionCommandHandler(IDaySessionRepository sessions, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _sessions = sessions;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<DaySessionResponse>> Handle(OpenDaySessionCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _sessions.ExistsAsync(s => s.TillId == request.TillId
            && s.Status == Domain.DaySession.Open, ct))
        {
            return Result<DaySessionResponse>.Failure(Errors.Conflict(
                "Till already has an OPEN day session — close it before opening another."));
        }

        var created = Domain.DaySession.Create(request.StoreId, request.TillId,
            request.OpenedBy, request.OpeningCash);
        if (created.IsFailure)
        {
            return Result<DaySessionResponse>.Failure(created.Error!);
        }

        var session = created.Value!;
        _sessions.Add(session);

        await _outbox.AddAsync("DaySession", session.Id, nameof(PosDaySessionOpened),
            new PosDaySessionOpened(_tenant.TenantId, session.Id, session.StoreId,
                session.TillId, session.OpeningCash, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<DaySessionResponse>.Failure(Errors.Conflict(
                "Day session could not be opened: a conflicting session already exists."));
        }

        return Result<DaySessionResponse>.Success(DaySessionResponse.From(session));
    }
}
