using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.IntegrationConfigs;

/// <summary>
/// Deletes a configuration. A configuration has no children, so it can
/// always be deleted — removing a vendor's setting is how that setting
/// is switched off.
/// </summary>
public sealed record DeleteIntegrationConfigCommand(Guid IntegrationConfigId) : ICommand;

public sealed class DeleteIntegrationConfigCommandValidator
    : AbstractValidator<DeleteIntegrationConfigCommand>
{
    public DeleteIntegrationConfigCommandValidator()
    {
        RuleFor(x => x.IntegrationConfigId).NotEmpty();
    }
}

public sealed class DeleteIntegrationConfigCommandHandler
    : IRequestHandler<DeleteIntegrationConfigCommand, Result>
{
    private readonly IIntegrationConfigRepository _configs;
    private readonly IUnitOfWork _uow;

    public DeleteIntegrationConfigCommandHandler(
        IIntegrationConfigRepository configs, IUnitOfWork uow)
    {
        _configs = configs;
        _uow = uow;
    }

    public async Task<Result> Handle(DeleteIntegrationConfigCommand cmd,
        CancellationToken ct)
    {
        var config = await _configs.GetByIdAsync(cmd.IntegrationConfigId, ct);
        if (config is null)
        {
            return Result.Failure(Errors.NotFound("IntegrationConfig"));
        }

        _configs.Remove(config);
        await _uow.SaveChangesAsync(ct);
        return Result.Success();
    }
}
