using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ExternalSystems;

/// <summary>
/// Deletes a system only while nothing references it — a system with
/// configurations or webhooks is in use and cannot be deleted (409).
/// Deactivation is the normal retire path.
/// </summary>
public sealed record DeleteExternalSystemCommand(Guid ExternalSystemId) : ICommand;

public sealed class DeleteExternalSystemCommandValidator
    : AbstractValidator<DeleteExternalSystemCommand>
{
    public DeleteExternalSystemCommandValidator()
    {
        RuleFor(x => x.ExternalSystemId).NotEmpty();
    }
}

public sealed class DeleteExternalSystemCommandHandler
    : IRequestHandler<DeleteExternalSystemCommand, Result>
{
    private readonly IExternalSystemRepository _systems;
    private readonly IIntegrationConfigRepository _configs;
    private readonly IWebhookRepository _webhooks;
    private readonly IUnitOfWork _uow;

    public DeleteExternalSystemCommandHandler(IExternalSystemRepository systems,
        IIntegrationConfigRepository configs, IWebhookRepository webhooks,
        IUnitOfWork uow)
    {
        _systems = systems;
        _configs = configs;
        _webhooks = webhooks;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteExternalSystemCommand cmd,
        CancellationToken ct)
    {
        var system = await _systems.GetByIdAsync(cmd.ExternalSystemId, ct);
        if (system is null)
        {
            return Result.Failure(Errors.NotFound("ExternalSystem"));
        }

        if (await _configs.ExistsAsync(
            c => c.ExternalSystemId == cmd.ExternalSystemId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "The system has configurations and cannot be deleted."));
        }

        if (await _webhooks.ExistsAsync(
            w => w.ExternalSystemId == cmd.ExternalSystemId, ct))
        {
            return Result.Failure(Errors.Conflict(
                "The system has webhooks and cannot be deleted."));
        }

        _systems.Remove(system);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
