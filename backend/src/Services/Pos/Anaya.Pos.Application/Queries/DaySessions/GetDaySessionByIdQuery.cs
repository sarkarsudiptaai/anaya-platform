using Anaya.Shared.Kernel;
using Anaya.Pos.Application.Cqrs;
using Anaya.Pos.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Pos.Application.Queries.DaySessions;

public sealed record GetDaySessionByIdQuery(Guid DaySessionId) : IQuery<DaySessionResponse>;

public sealed class GetDaySessionByIdQueryValidator : AbstractValidator<GetDaySessionByIdQuery>
{
    public GetDaySessionByIdQueryValidator()
    {
        RuleFor(x => x.DaySessionId).NotEmpty();
    }
}

public sealed class GetDaySessionByIdQueryHandler
    : IRequestHandler<GetDaySessionByIdQuery, Result<DaySessionResponse>>
{
    private readonly IDaySessionRepository _sessions;

    public GetDaySessionByIdQueryHandler(IDaySessionRepository sessions)
    {
        _sessions = sessions;
    }

    public async Task<Result<DaySessionResponse>> Handle(GetDaySessionByIdQuery query,
        CancellationToken ct)
    {
        var session = await _sessions.GetByIdAsync(query.DaySessionId, ct);
        if (session is null)
        {
            return Result<DaySessionResponse>.Failure(Errors.NotFound("DaySession"));
        }

        return Result<DaySessionResponse>.Success(DaySessionResponse.From(session));
    }
}
