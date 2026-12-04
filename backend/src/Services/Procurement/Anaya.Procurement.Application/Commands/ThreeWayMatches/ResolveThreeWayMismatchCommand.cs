using Anaya.Procurement.Application.Cqrs;
using Anaya.Procurement.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Procurement.Application.Commands.ThreeWayMatches;

/// <summary>
/// A person accepts a match variance. The record keeps its MISMATCH status
/// and the variance — resolution only unblocks approval of the invoice. The
/// resolver id comes from the caller (the Api passes the authenticated user's id).
/// </summary>
public sealed record ResolveThreeWayMismatchCommand(Guid ThreeWayMatchId, Guid ResolvedBy) : ICommand<ThreeWayMatchResponse>;

public sealed class ResolveThreeWayMismatchCommandValidator : AbstractValidator<ResolveThreeWayMismatchCommand>
{
    public ResolveThreeWayMismatchCommandValidator()
    {
        RuleFor(x => x.ThreeWayMatchId).NotEmpty();
        RuleFor(x => x.ResolvedBy).NotEmpty();
    }
}

public sealed class ResolveThreeWayMismatchCommandHandler : IRequestHandler<ResolveThreeWayMismatchCommand, Result<ThreeWayMatchResponse>>
{
    private readonly IThreeWayMatchRepository _matches;
    private readonly IUnitOfWork _uow;

    public ResolveThreeWayMismatchCommandHandler(IThreeWayMatchRepository matches, IUnitOfWork uow)
    {
        _matches = matches;
        _uow = uow;
    }

    public async Task<Result<ThreeWayMatchResponse>> Handle(ResolveThreeWayMismatchCommand cmd, CancellationToken ct)
    {
        var match = await _matches.GetByIdAsync(cmd.ThreeWayMatchId, ct);
        if (match is null)
        {
            return Result<ThreeWayMatchResponse>.Failure(Errors.NotFound($"Three-way match {cmd.ThreeWayMatchId} was not found."));
        }

        var resolved = match.Resolve(cmd.ResolvedBy);
        if (resolved.IsFailure)
        {
            return Result<ThreeWayMatchResponse>.Failure(resolved.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ThreeWayMatchResponse>.Success(ThreeWayMatchResponse.From(match));
    }
}
