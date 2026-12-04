using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Commands.ExternalSystems;

/// <summary>
/// Updates a system's name and base URL, in either status. The code and
/// the system type never change after registration. No outbox event — a
/// configuration edit is operational, not a domain event for other services.
/// </summary>
public sealed record UpdateExternalSystemCommand(Guid ExternalSystemId,
    UpdateExternalSystemRequest Request)
    : ICommand<ExternalSystemResponse>;

public sealed class UpdateExternalSystemCommandValidator
    : AbstractValidator<UpdateExternalSystemCommand>
{
    public UpdateExternalSystemCommandValidator()
    {
        RuleFor(x => x.ExternalSystemId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(256);
        RuleFor(x => x.Request.BaseUrl).MaximumLength(512)
            .Must(url => string.IsNullOrWhiteSpace(url)
                || (Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)))
            .WithMessage("BaseUrl must be a valid absolute http(s) URL.");
    }
}

public sealed class UpdateExternalSystemCommandHandler
    : IRequestHandler<UpdateExternalSystemCommand, Result<ExternalSystemResponse>>
{
    private readonly IExternalSystemRepository _systems;
    private readonly IUnitOfWork _uow;

    public UpdateExternalSystemCommandHandler(IExternalSystemRepository systems,
        IUnitOfWork uow)
    {
        _systems = systems;
        _uow = uow;
    }

    public async Task<Result<ExternalSystemResponse>> Handle(
        UpdateExternalSystemCommand cmd, CancellationToken ct)
    {
        var system = await _systems.GetByIdAsync(cmd.ExternalSystemId, ct);
        if (system is null)
        {
            return Result<ExternalSystemResponse>.Failure(
                Errors.NotFound("ExternalSystem"));
        }

        var updated = system.Update(cmd.Request.Name, cmd.Request.BaseUrl);
        if (updated.IsFailure)
        {
            return Result<ExternalSystemResponse>.Failure(updated.Error!);
        }

        await _uow.SaveChangesAsync(ct);
        return Result<ExternalSystemResponse>.Success(
            ExternalSystemResponse.From(system));
    }
}
