using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.ExternalSystems;

/// <summary>
/// Paged system list, filterable by system type and status.
/// </summary>
public sealed record ListExternalSystemsQuery(PaginationParams Paging,
    string? SystemType, string? Status)
    : IQuery<PagedResult<ExternalSystemResponse>>;

public sealed class ListExternalSystemsQueryValidator
    : AbstractValidator<ListExternalSystemsQuery>
{
    public ListExternalSystemsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.SystemType).Must(s => s is null
                or Domain.ExternalSystem.Payment or Domain.ExternalSystem.Marketplace
                or Domain.ExternalSystem.Logistics or Domain.ExternalSystem.EInvoice
                or Domain.ExternalSystem.Bank or Domain.ExternalSystem.Sso)
            .WithMessage("SystemType must be PAYMENT, MARKETPLACE, LOGISTICS, EINVOICE, BANK or SSO.");
        RuleFor(x => x.Status).Must(s => s is null
                or Domain.ExternalSystem.Active or Domain.ExternalSystem.Inactive)
            .WithMessage("Status must be ACTIVE or INACTIVE.");
    }
}

public sealed class ListExternalSystemsQueryHandler
    : IRequestHandler<ListExternalSystemsQuery,
        Result<PagedResult<ExternalSystemResponse>>>
{
    private readonly IExternalSystemRepository _systems;

    public ListExternalSystemsQueryHandler(IExternalSystemRepository systems)
    {
        _systems = systems;
    }

    public async Task<Result<PagedResult<ExternalSystemResponse>>> Handle(
        ListExternalSystemsQuery query, CancellationToken ct)
    {
        var page = await _systems.ListAsync(s =>
            (query.SystemType == null || s.SystemType == query.SystemType)
            && (query.Status == null || s.Status == query.Status),
            query.Paging, ct);
        return Result<PagedResult<ExternalSystemResponse>>.Success(
            new PagedResult<ExternalSystemResponse>(
                page.Items.Select(ExternalSystemResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
