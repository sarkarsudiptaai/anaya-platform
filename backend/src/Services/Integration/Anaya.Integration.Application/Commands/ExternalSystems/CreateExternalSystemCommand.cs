using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Integration.Application.Commands.ExternalSystems;

/// <summary>
/// Registers a third-party system (one of the 7 external integration
/// points). The code is the business key, unique per tenant (409 on a
/// duplicate, with a 23505 race fallback). No vendor is named or
/// configured here beyond what the caller supplies — external
/// integrations stay as placeholders. Emits
/// <c>ExternalSystemRegistered</c>.
/// </summary>
public sealed record CreateExternalSystemCommand(CreateExternalSystemRequest Request)
    : ICommand<ExternalSystemResponse>;

public sealed class CreateExternalSystemCommandValidator
    : AbstractValidator<CreateExternalSystemCommand>
{
    public CreateExternalSystemCommandValidator()
    {
        RuleFor(x => x.Request.Code).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(256);
        RuleFor(x => x.Request.SystemType).Must(s => s is Domain.ExternalSystem.Payment
                or Domain.ExternalSystem.Marketplace or Domain.ExternalSystem.Logistics
                or Domain.ExternalSystem.EInvoice or Domain.ExternalSystem.Bank
                or Domain.ExternalSystem.Sso)
            .WithMessage("SystemType must be PAYMENT, MARKETPLACE, LOGISTICS, EINVOICE, BANK or SSO.");
        RuleFor(x => x.Request.BaseUrl).MaximumLength(512)
            .Must(url => string.IsNullOrWhiteSpace(url)
                || (Uri.TryCreate(url, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)))
            .WithMessage("BaseUrl must be a valid absolute http(s) URL.");
    }
}

public sealed class CreateExternalSystemCommandHandler
    : IRequestHandler<CreateExternalSystemCommand, Result<ExternalSystemResponse>>
{
    private readonly IExternalSystemRepository _systems;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateExternalSystemCommandHandler(IExternalSystemRepository systems,
        IUnitOfWork uow, IOutboxWriter outbox, ITenantProvider tenant)
    {
        _systems = systems;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<ExternalSystemResponse>> Handle(
        CreateExternalSystemCommand cmd, CancellationToken ct)
    {
        var request = cmd.Request;

        if (await _systems.ExistsAsync(
            s => s.Code == request.Code, ct))
        {
            return Result<ExternalSystemResponse>.Failure(Errors.Conflict(
                $"A system with code '{request.Code}' already exists."));
        }

        var created = Domain.ExternalSystem.Create(request.Code, request.Name,
            request.SystemType, request.BaseUrl);
        if (created.IsFailure)
        {
            return Result<ExternalSystemResponse>.Failure(created.Error!);
        }

        var system = created.Value!;
        _systems.Add(system);

        await _outbox.AddAsync("ExternalSystem", system.Id,
            nameof(ExternalSystemRegistered),
            new ExternalSystemRegistered(_tenant.TenantId, system.Id,
                system.Code, system.SystemType, DateTimeOffset.UtcNow), ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresExceptionHelper.IsUniqueViolation(ex))
        {
            return Result<ExternalSystemResponse>.Failure(Errors.Conflict(
                $"A system with code '{request.Code}' already exists."));
        }

        return Result<ExternalSystemResponse>.Success(
            ExternalSystemResponse.From(system));
    }
}
