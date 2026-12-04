using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.CycleCounts;

/// <summary>Starts a DRAFT count (DRAFT → IN_PROGRESS). Lines can only be recorded while the count is in progress.</summary>
public sealed record StartCycleCountCommand(Guid CycleCountId) : ICommand<CycleCountResponse>;

public sealed class StartCycleCountCommandValidator : AbstractValidator<StartCycleCountCommand>
{
    public StartCycleCountCommandValidator()
    {
        RuleFor(x => x.CycleCountId).NotEmpty();
    }
}

public sealed class StartCycleCountCommandHandler : IRequestHandler<StartCycleCountCommand, Result<CycleCountResponse>>
{
    private readonly ICycleCountRepository _counts;
    private readonly IUnitOfWork _uow;

    public StartCycleCountCommandHandler(ICycleCountRepository counts, IUnitOfWork uow)
    {
        _counts = counts;
        _uow = uow;
    }

    public async Task<Result<CycleCountResponse>> Handle(StartCycleCountCommand cmd, CancellationToken ct)
    {
        var count = await _counts.GetByIdAsync(cmd.CycleCountId, ct);
        if (count is null)
        {
            return Result<CycleCountResponse>.Failure(Errors.NotFound("CycleCount"));
        }

        var started = count.Start();
        if (started.IsFailure)
        {
            return Result<CycleCountResponse>.Failure(started.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<CycleCountResponse>.Success(CycleCountResponse.From(count));
    }
}
