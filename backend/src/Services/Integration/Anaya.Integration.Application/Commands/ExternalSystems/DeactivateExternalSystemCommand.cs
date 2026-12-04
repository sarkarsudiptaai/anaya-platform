using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ExternalSystems;

/// <summary>Deactivates an ACTIVE system. No outbox event — operational.</summary>
public sealed record DeactivateExternalSystemCommand(Guid ExternalSystemId)
    : ICommand<ExternalSystemResponse>;

public sealed class DeactivateExternalSystemCommandValidator
    : AbstractValidator<DeactivateExternalSystemCommand>
{
    public DeactivateExternalSystemCommandValidator()
    {
        RuleFor(x => x.ExternalSystemId).NotEmpty();
    }
}

public sealed class DeactivateExternalSystemCommandHandler
    : IRequestHandler<DeactivateExternalSystemCommand, Result<ExternalSystemResponse>>
{
    private readonly IExternalSystemRepository _systems;
    private readonly IUnitOfWork _uow;

    public DeactivateExternalSystemCommandHandler(IExternalSystemRepository systems,
        IUnitOfWork uow)
    {
        _systems = systems;
        _uow = uow;
    }

    public async Task<Result<ExternalSystemResponse>> Handle(
        DeactivateExternalSystemCommand cmd, CancellationToken ct)
    {
        var system = await _systems.GetByIdAsync(cmd.ExternalSystemId, ct);
        if (system is null)
        {
            return Result<ExternalSystemResponse>.Failure(
                Errors.NotFound("ExternalSystem"));
        }

        var deactivated = system.Deactivate();
        if (deactivated.IsFailure)
        {
            return Result<ExternalSystemResponse>.Failure(deactivated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ExternalSystemResponse>.Success(
            ExternalSystemResponse.From(system));
    }
}
