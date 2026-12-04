using System.Text.Json;
using Anaya.Catalog.Application.Cqrs;
using Anaya.Catalog.Application.Repositories;
using Anaya.Shared.Kernel;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.Caching.Distributed;

namespace Anaya.Catalog.Application.Queries.Skus;

/// <summary>
/// Single-SKU read through a 5-minute read-through cache when an
/// <see cref="IDistributedCache"/> is registered (Redis in production, in-memory
/// in dev). The cache is optional: when it is null the handler works exactly the
/// same, straight from the database. Writes remove the cached entry.
/// </summary>
public sealed record GetSkuByIdQuery(Guid SkuId) : IQuery<SkuResponse>;

public sealed class GetSkuByIdQueryValidator : AbstractValidator<GetSkuByIdQuery>
{
    public GetSkuByIdQueryValidator()
    {
        RuleFor(x => x.SkuId).NotEmpty();
    }
}

public sealed class GetSkuByIdQueryHandler : IRequestHandler<GetSkuByIdQuery, Result<SkuResponse>>
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions CacheJson = new(JsonSerializerDefaults.Web);

    private readonly ISkuRepository _skus;
    private readonly ITenantProvider _tenant;
    private readonly IDistributedCache? _cache;

    public GetSkuByIdQueryHandler(ISkuRepository skus, ITenantProvider tenant, IDistributedCache? cache = null)
    {
        _skus = skus;
        _tenant = tenant;
        _cache = cache;
    }

    public async Task<Result<SkuResponse>> Handle(GetSkuByIdQuery query, CancellationToken ct)
    {
        var cacheKey = $"sku:{_tenant.TenantId}:{query.SkuId}";
        if (_cache is not null)
        {
            var cached = await _cache.GetStringAsync(cacheKey, ct);
            if (cached is not null)
            {
                var hit = JsonSerializer.Deserialize<SkuResponse>(cached, CacheJson);
                if (hit is not null)
                {
                    return Result<SkuResponse>.Success(hit);
                }
            }
        }

        var sku = await _skus.GetByIdAsync(query.SkuId, ct);
        if (sku is null)
        {
            return Result<SkuResponse>.Failure(Errors.NotFound($"SKU {query.SkuId} was not found."));
        }

        var response = SkuResponse.From(sku);
        if (_cache is not null)
        {
            await _cache.SetStringAsync(cacheKey, JsonSerializer.Serialize(response, CacheJson),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = CacheLifetime }, ct);
        }

        return Result<SkuResponse>.Success(response);
    }
}
