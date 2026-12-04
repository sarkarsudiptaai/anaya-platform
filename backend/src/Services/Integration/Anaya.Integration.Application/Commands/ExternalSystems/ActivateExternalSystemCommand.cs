using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ExternalSystems;

/// <summary>Reactivates an INACTIVE system. No outbox event — operational.</summary>
public sealed record ActivateExternalSystemCommand(Guid ExternalSystemId)
    : ICommand<ExternalSystemResponse>;

public sealed class ActivateExternalSystemCommandValidator
    : AbstractValidator<ActivateExternalSystemCommand>
{
    public ActivateExternalSystemCommandValidator()
    {
        RuleFor(x => x.ExternalSystemId).NotEmpty();
    }
}

public sealed class ActivateExternalSystemCommandHandler
    : IRequestHandler<ActivateExternalSystemCommand, Result<ExternalSystemResponse>>
{
    private readonly IExternalSystemRepository _systems;
    private readonly IUnitOfWork _uow;

    public ActivateExternalSystemCommandHandler(IExternalSystemRepository systems,
        IUnitOfWork uow)
    {
        _systems = systems;
        _uow = uow;
    }

    public async Task<Result<ExternalSystemResponse>> Handle(
        ActivateExternalSystemCommand cmd, CancellationToken ct)
    {
        var system = await _systems.GetByIdAsync(cmd.ExternalSystemId, ct);
        if (system is null)
        {
            return Result<ExternalSystemResponse>.Failure(
                Errors.NotFound("ExternalSystem"));
        }

        var activated = system.Activate();
        if (activated.IsFailure)
        {
            return Result<ExternalSystemResponse>.Failure(activated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ExternalSystemResponse>.Success(
            ExternalSystemResponse.From(system));
    }
}
