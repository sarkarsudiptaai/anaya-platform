using Anaya.Shared.Kernel;
using Anaya.Warehouse.Application.Cqrs;
using Anaya.Warehouse.Application.Repositories;
using FluentValidation;
using MediatR;

namespace Anaya.Warehouse.Application.Commands.Putaways;

/// <summary>Starts a DRAFT putaway: the dock work begins. Wrong-state → 400.</summary>
public sealed record StartPutawayCommand(Guid PutawayId) : ICommand<PutawayResponse>;

public sealed class StartPutawayCommandValidator : AbstractValidator<StartPutawayCommand>
{
    public StartPutawayCommandValidator()
    {
        RuleFor(x => x.PutawayId).NotEmpty();
    }
}

public sealed class StartPutawayCommandHandler
    : IRequestHandler<StartPutawayCommand, Result<PutawayResponse>>
{
    private readonly IPutawayRepository _putaways;
    private readonly IUnitOfWork _uow;

    public StartPutawayCommandHandler(IPutawayRepository putaways, IUnitOfWork uow)
    {
        _putaways = putaways;
        _uow = uow;
    }

    public async Task<Result<PutawayResponse>> Handle(StartPutawayCommand cmd,
        CancellationToken ct)
    {
        var putaway = await _putaways.GetByIdAsync(cmd.PutawayId, ct);
        if (putaway is null)
        {
            return Result<PutawayResponse>.Failure(Errors.NotFound("Putaway"));
        }

        var started = putaway.Start();
        if (started.IsFailure)
        {
            return Result<PutawayResponse>.Failure(started.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<PutawayResponse>.Success(PutawayResponse.From(putaway));
    }
}
