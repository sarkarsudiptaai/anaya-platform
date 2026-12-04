using Anaya.Reporting.Application.Cqrs;
using Anaya.Reporting.Application.Repositories;
using Anaya.Reporting.Domain;
using Anaya.Shared.Contracts;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Reporting.Application.Commands.Dashboards;

/// <summary>
/// Creates a dashboard. Emits <c>DashboardCreated</c>. The creator id
/// travels in the command (from the JWT sub claim), never in the body.
/// </summary>
public sealed record CreateDashboardCommand(CreateDashboardRequest Request, Guid CreatedBy)
    : ICommand<DashboardResponse>;

public sealed class CreateDashboardCommandValidator : AbstractValidator<CreateDashboardCommand>
{
    public CreateDashboardCommandValidator()
    {
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Request.OwnerType).Must(t => t is Domain.Dashboard.Role or Domain.Dashboard.User)
            .WithMessage("OwnerType must be ROLE or USER.");
        RuleFor(x => x.Request.OwnerId).NotEmpty().MaximumLength(128);
        RuleFor(x => x.CreatedBy).NotEqual(Guid.Empty);
    }
}

public sealed class CreateDashboardCommandHandler
    : IRequestHandler<CreateDashboardCommand, Result<DashboardResponse>>
{
    private readonly IDashboardRepository _dashboards;
    private readonly IUnitOfWork _uow;
    private readonly IOutboxWriter _outbox;
    private readonly ITenantProvider _tenant;

    public CreateDashboardCommandHandler(IDashboardRepository dashboards, IUnitOfWork uow,
        IOutboxWriter outbox, ITenantProvider tenant)
    {
        _dashboards = dashboards;
        _uow = uow;
        _outbox = outbox;
        _tenant = tenant;
    }

    public async Task<Result<DashboardResponse>> Handle(CreateDashboardCommand cmd,
        CancellationToken ct)
    {
        var request = cmd.Request;

        var created = Domain.Dashboard.Create(_tenant.TenantId, request.Name,
            request.OwnerType, request.OwnerId, request.IsDefault, cmd.CreatedBy);
        if (created.IsFailure)
        {
            return Result<DashboardResponse>.Failure(created.Error!);
        }

        var dashboard = created.Value!;
        _dashboards.Add(dashboard);

        await _outbox.AddAsync("Dashboard", dashboard.Id, nameof(DashboardCreated),
            new DashboardCreated(_tenant.TenantId, dashboard.Id, dashboard.Name,
                dashboard.OwnerType, dashboard.OwnerId, DateTimeOffset.UtcNow), ct);

        await _uow.SaveChangesAsync(ct);
        return Result<DashboardResponse>.Success(DashboardResponse.From(dashboard));
    }
}
