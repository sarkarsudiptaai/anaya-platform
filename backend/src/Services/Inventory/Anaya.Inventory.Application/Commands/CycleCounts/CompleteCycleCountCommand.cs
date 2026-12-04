using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.CycleCounts;

/// <summary>Completes an IN_PROGRESS count (IN_PROGRESS → COMPLETED). Completing freezes the lines; only a completed count can be posted.</summary>
public sealed record CompleteCycleCountCommand(Guid CycleCountId) : ICommand<CycleCountResponse>;

public sealed class CompleteCycleCountCommandValidator : AbstractValidator<CompleteCycleCountCommand>
{
    public CompleteCycleCountCommandValidator()
    {
        RuleFor(x => x.CycleCountId).NotEmpty();
    }
}

public sealed class CompleteCycleCountCommandHandler : IRequestHandler<CompleteCycleCountCommand, Result<CycleCountResponse>>
{
    private readonly ICycleCountRepository _counts;
    private readonly IUnitOfWork _uow;

    public CompleteCycleCountCommandHandler(ICycleCountRepository counts, IUnitOfWork uow)
    {
        _counts = counts;
        _uow = uow;
    }

    public async Task<Result<CycleCountResponse>> Handle(CompleteCycleCountCommand cmd, CancellationToken ct)
    {
        var count = await _counts.GetByIdAsync(cmd.CycleCountId, ct);
        if (count is null)
        {
            return Result<CycleCountResponse>.Failure(Errors.NotFound("CycleCount"));
        }

        var completed = count.Complete();
        if (completed.IsFailure)
        {
            return Result<CycleCountResponse>.Failure(completed.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<CycleCountResponse>.Success(CycleCountResponse.From(count));
    }
}
