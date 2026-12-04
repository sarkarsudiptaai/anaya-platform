using Anaya.Inventory.Application.Cqrs;
using Anaya.Inventory.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Inventory.Application.Commands.CycleCounts;

/// <summary>Creates a planned physical stock count for a store on a date, in DRAFT. Lines are added after the count starts.</summary>
public sealed record CreateCycleCountCommand(CreateCycleCountRequest Request)
    : ICommand<CycleCountResponse>;

public sealed class CreateCycleCountCommandValidator : AbstractValidator<CreateCycleCountCommand>
{
    public CreateCycleCountCommandValidator()
    {
        RuleFor(x => x.Request.StoreId).NotEmpty();
    }
}

public sealed class CreateCycleCountCommandHandler : IRequestHandler<CreateCycleCountCommand, Result<CycleCountResponse>>
{
    private readonly ICycleCountRepository _counts;
    private readonly IUnitOfWork _uow;

    public CreateCycleCountCommandHandler(ICycleCountRepository counts, IUnitOfWork uow)
    {
        _counts = counts;
        _uow = uow;
    }

    public async Task<Result<CycleCountResponse>> Handle(CreateCycleCountCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.CycleCount.Create(request.StoreId, request.CountDate, request.CountedBy);
        if (created.IsFailure)
        {
            return Result<CycleCountResponse>.Failure(created.Error!);
        }

        _counts.Add(created.Value!);
        await _uow.SaveChangesAsync(ct);
        return Result<CycleCountResponse>.Success(CycleCountResponse.From(created.Value!));
    }
}
