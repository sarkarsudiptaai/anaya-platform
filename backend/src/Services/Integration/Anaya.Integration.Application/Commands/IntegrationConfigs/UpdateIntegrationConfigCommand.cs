using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.IntegrationConfigs;

/// <summary>
/// Updates a configuration's value and secret flag. The key never
/// changes — it is the setting's identity. No outbox event.
/// </summary>
public sealed record UpdateIntegrationConfigCommand(Guid IntegrationConfigId,
    UpdateIntegrationConfigRequest Request)
    : ICommand<IntegrationConfigResponse>;

public sealed class UpdateIntegrationConfigCommandValidator
    : AbstractValidator<UpdateIntegrationConfigCommand>
{
    public UpdateIntegrationConfigCommandValidator()
    {
        RuleFor(x => x.IntegrationConfigId).NotEmpty();
        RuleFor(x => x.Request.ConfigValue).MaximumLength(4096);
    }
}

public sealed class UpdateIntegrationConfigCommandHandler
    : IRequestHandler<UpdateIntegrationConfigCommand, Result<IntegrationConfigResponse>>
{
    private readonly IIntegrationConfigRepository _configs;
    private readonly IUnitOfWork _uow;

    public UpdateIntegrationConfigCommandHandler(
        IIntegrationConfigRepository configs, IUnitOfWork uow)
    {
        _configs = configs;
        _uow = uow;
    }

    public async Task<Result<IntegrationConfigResponse>> Handle(
        UpdateIntegrationConfigCommand cmd, CancellationToken ct)
    {
        var config = await _configs.GetByIdAsync(cmd.IntegrationConfigId, ct);
        if (config is null)
        {
            return Result<IntegrationConfigResponse>.Failure(
                Errors.NotFound("IntegrationConfig"));
        }

        var updated = config.Update(cmd.Request.ConfigValue, cmd.Request.IsSecret);
        if (updated.IsFailure)
        {
            return Result<IntegrationConfigResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<IntegrationConfigResponse>.Success(
            IntegrationConfigResponse.From(config));
    }
}
