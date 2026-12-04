using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Integration.Application.Commands.IntegrationConfigs;

/// <summary>
/// Sets one configuration value for an external system. The key is
/// unique per system, per tenant (409 on a duplicate, with a 23505 race
/// fallback). The value is caller-owned text — for a secret it is a
/// SECRET REFERENCE only, never the raw secret value. No outbox event —
/// configuration is read by the vendor adapter from the API, not followed
/// through events.
/// </summary>
public sealed record CreateIntegrationConfigCommand(CreateIntegrationConfigRequest Request)
    : ICommand<IntegrationConfigResponse>;

public sealed class CreateIntegrationConfigCommandValidator
    : AbstractValidator<CreateIntegrationConfigCommand>
{
    public CreateIntegrationConfigCommandValidator()
    {
        RuleFor(x => x.Request.ExternalSystemId).NotEmpty();
        RuleFor(x => x.Request.ConfigKey).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Request.ConfigValue).MaximumLength(4096);
    }
}

public sealed class CreateIntegrationConfigCommandHandler
    : IRequestHandler<CreateIntegrationConfigCommand, Result<IntegrationConfigResponse>>
{
    private readonly IIntegrationConfigRepository _configs;
    private readonly IExternalSystemRepository _systems;
    private readonly IUnitOfWork _uow;

    public CreateIntegrationConfigCommandHandler(
        IIntegrationConfigRepository configs, IExternalSystemRepository systems,
        IUnitOfWork uow)
    {
        _configs = configs;
        _systems = systems;
        _uow = uow;
    }

    public async Task<Result<IntegrationConfigResponse>> Handle(
        CreateIntegrationConfigCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _systems.GetByIdAsync(request.ExternalSystemId, ct) is null)
        {
            return Result<IntegrationConfigResponse>.Failure(
                Errors.NotFound("ExternalSystem"));
        }

        if (await _configs.ExistsAsync(
            c => c.ExternalSystemId == request.ExternalSystemId
                && c.ConfigKey == request.ConfigKey, ct))
        {
            return Result<IntegrationConfigResponse>.Failure(Errors.Conflict(
                $"A configuration with key '{request.ConfigKey}' already exists for this system."));
        }

        var created = Domain.IntegrationConfig.Create(request.ExternalSystemId,
            request.ConfigKey, request.ConfigValue, request.IsSecret);
        if (created.IsFailure)
        {
            return Result<IntegrationConfigResponse>.Failure(created.Error!);
        }

        var config = created.Value!;
        _configs.Add(config);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<IntegrationConfigResponse>.Failure(Errors.Conflict(
                $"A configuration with key '{request.ConfigKey}' already exists for this system."));
        }

        return Result<IntegrationConfigResponse>.Success(
            IntegrationConfigResponse.From(config));
    }
}
