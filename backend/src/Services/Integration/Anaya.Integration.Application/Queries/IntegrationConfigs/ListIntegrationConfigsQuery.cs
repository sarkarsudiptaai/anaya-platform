using Anaya.Integration.Application.Cqrs;
using Anaya.Integration.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;

namespace Anaya.Integration.Application.Queries.IntegrationConfigs;

/// <summary>
/// Paged config list, filterable by owning system and key.
/// </summary>
public sealed record ListIntegrationConfigsQuery(PaginationParams Paging,
    Guid? ExternalSystemId, string? ConfigKey)
    : IQuery<PagedResult<IntegrationConfigResponse>>;

public sealed class ListIntegrationConfigsQueryValidator
    : AbstractValidator<ListIntegrationConfigsQuery>
{
    public ListIntegrationConfigsQueryValidator()
    {
        RuleFor(x => x.Paging.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.Paging.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.ExternalSystemId).Must(id => id is null || id != Guid.Empty)
            .WithMessage("ExternalSystemId must be empty or a valid id.");
    }
}

public sealed class ListIntegrationConfigsQueryHandler
    : IRequestHandler<ListIntegrationConfigsQuery,
        Result<PagedResult<IntegrationConfigResponse>>>
{
    private readonly IIntegrationConfigRepository _configs;

    public ListIntegrationConfigsQueryHandler(IIntegrationConfigRepository configs)
    {
        _configs = configs;
    }

    public async Task<Result<PagedResult<IntegrationConfigResponse>>> Handle(
        ListIntegrationConfigsQuery query, CancellationToken ct)
    {
        var page = await _configs.ListAsync(c =>
            (query.ExternalSystemId == null || c.ExternalSystemId == query.ExternalSystemId)
            && (query.ConfigKey == null || c.ConfigKey == query.ConfigKey),
            query.Paging, ct);
        return Result<PagedResult<IntegrationConfigResponse>>.Success(
            new PagedResult<IntegrationConfigResponse>(
                page.Items.Select(IntegrationConfigResponse.From).ToList(),
                page.Page, page.PageSize, page.Total));
    }
}
