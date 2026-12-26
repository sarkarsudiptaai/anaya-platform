using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Anaya.Orders.Application;
using Anaya.Shared.Kernel;

namespace Anaya.Orders.Infrastructure;

/// <summary>
/// C7 checkout authority over HTTP: Pricing effective prices, Catalog
/// tax-rates (listed/HSN/GST), Inventory ATP — the public storefront
/// reads, called service-to-service on the configured base URLs
/// (StorefrontCheckout:*; localhost ports by default, docker DNS names
/// via environment). Saved addresses resolve by forwarding the
/// customer's own bearer token to Customer /me/addresses, so Orders
/// never sees another customer's address and needs no staff credential.
/// Any non-success/timeout is a failure Result: checkout answers 503
/// rather than guessing a price, tax rate or stock level.
/// </summary>
public sealed class HttpStorefrontCheckoutAuthority(
    HttpClient http, StorefrontCheckoutOptions options)
    : IStorefrontCheckoutAuthority
{
    private static readonly JsonSerializerOptions Json =
        new(JsonSerializerDefaults.Web);

    private sealed record PriceDto(
        Guid SkuId, decimal? Price, decimal? Mrp, string Currency,
        decimal? TaxRatePercent, bool PriceIncludesTax);

    private sealed record TaxRateDto(
        Guid SkuId, bool Listed, string? HsnCode,
        decimal? TaxRatePercent, decimal CessRatePercent);

    private sealed record AvailabilityDto(
        Guid SkuId, decimal Atp, bool InStock, string Status);

    private sealed record AddressDto(
        Guid Id, string Label, string FullName, string? Phone, string Line1,
        string? Line2, string City, string State, string Pincode,
        bool IsDefault);

    public async Task<Result<IReadOnlyList<StorefrontAuthorityLine>>>
        ResolveLinesAsync(Guid tenantId, Guid storeId,
            IReadOnlyList<Guid> skuIds, CancellationToken ct = default)
    {
        var ids = string.Join(",", skuIds);
        try
        {
            var pricesTask = GetAsync<List<PriceDto>>(
                $"{Trim(options.PricingBaseUrl)}/api/storefront/prices" +
                $"?tenantId={tenantId}&storeId={storeId}&skuIds={ids}", ct);
            var taxTask = GetAsync<List<TaxRateDto>>(
                $"{Trim(options.CatalogBaseUrl)}/api/storefront/tax-rates" +
                $"?tenantId={tenantId}&skuIds={ids}", ct);
            var atpTask = GetAsync<List<AvailabilityDto>>(
                $"{Trim(options.InventoryBaseUrl)}/api/storefront/availability" +
                $"?tenantId={tenantId}&storeId={storeId}&skuIds={ids}", ct);
            await Task.WhenAll(pricesTask, taxTask, atpTask);

            var prices = (await pricesTask)?.ToDictionary(p => p.SkuId);
            var taxes = (await taxTask)?.ToDictionary(t => t.SkuId);
            var atps = (await atpTask)?.ToDictionary(a => a.SkuId);
            if (prices is null || taxes is null || atps is null)
            {
                return Failure();
            }

            var lines = skuIds.Select(skuId =>
            {
                taxes.TryGetValue(skuId, out var tax);
                prices.TryGetValue(skuId, out var price);
                atps.TryGetValue(skuId, out var atp);
                return new StorefrontAuthorityLine(
                    skuId,
                    tax?.Listed ?? false,
                    price?.Price,
                    tax?.TaxRatePercent,
                    tax?.CessRatePercent ?? 0m,
                    tax?.HsnCode,
                    atp?.Atp ?? 0m);
            }).ToList();
            return Result<IReadOnlyList<StorefrontAuthorityLine>>.Success(lines);
        }
        catch (Exception ex) when (ex is HttpRequestException
            or TaskCanceledException or JsonException)
        {
            return Failure();
        }

        static Result<IReadOnlyList<StorefrontAuthorityLine>> Failure() =>
            Result<IReadOnlyList<StorefrontAuthorityLine>>.Failure(
                Errors.Validation("Storefront authority unavailable."));
    }

    public async Task<Result<StorefrontAddressSnapshot?>> ResolveAddressAsync(
        Guid addressId, string? bearerToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(bearerToken))
        {
            return Result<StorefrontAddressSnapshot?>.Success(null);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"{Trim(options.CustomerBaseUrl)}/api/storefront/me/addresses");
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", bearerToken);
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return Result<StorefrontAddressSnapshot?>.Failure(
                    Errors.Validation("Customer address read unavailable."));
            }

            var addresses = await response.Content
                .ReadFromJsonAsync<List<AddressDto>>(Json, ct);
            var match = addresses?.FirstOrDefault(a => a.Id == addressId);
            return Result<StorefrontAddressSnapshot?>.Success(match is null
                ? null
                : new StorefrontAddressSnapshot(
                    match.FullName, match.Phone ?? string.Empty, match.Line1,
                    match.Line2, match.City, match.State, match.Pincode));
        }
        catch (Exception ex) when (ex is HttpRequestException
            or TaskCanceledException or JsonException)
        {
            return Result<StorefrontAddressSnapshot?>.Failure(
                Errors.Validation("Customer address read unavailable."));
        }
    }

    public async Task<Result<bool>> ReserveStockAsync(Guid tenantId,
        Guid storeId, Guid orderId,
        IReadOnlyList<StorefrontCheckoutLineResponse> lines,
        CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(
                $"{Trim(options.InventoryBaseUrl)}/api/storefront/reserve",
                new
                {
                    tenantId, storeId, sourceId = orderId,
                    lines = lines.Select(l => new
                    { skuId = l.SkuId, qty = l.Quantity }).ToList(),
                }, Json, ct);
            if (response.IsSuccessStatusCode)
                return Result<bool>.Success(true);
            return Result<bool>.Failure(
                (int)response.StatusCode == 409
                    ? Errors.Conflict("Insufficient stock.")
                    : Errors.Validation("Inventory reserve unavailable."));
        }
        catch (Exception ex) when (ex is HttpRequestException
            or TaskCanceledException)
        {
            return Result<bool>.Failure(
                Errors.Validation("Inventory reserve unavailable."));
        }
    }

    public async Task ReleaseStockAsync(Guid tenantId, Guid orderId,
        CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(
                $"{Trim(options.InventoryBaseUrl)}/api/storefront/reserve/{orderId}/release",
                new { tenantId }, Json, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException
            or TaskCanceledException)
        {
            // Best-effort compensation; the B2B reservation TTL expires
            // the hold if this call is lost.
        }
    }

    public async Task<Result<StorefrontLoyaltyQuote>> QuoteLoyaltyAsync(
        string? bearerToken, int points, CancellationToken ct = default)
    {
        var result = await PostCustomerAsync<StorefrontLoyaltyQuote>(
            "me/loyalty/quote", bearerToken, new { points }, ct);
        return result ?? Result<StorefrontLoyaltyQuote>.Failure(
            Errors.Validation("Loyalty quote unavailable."));
    }

    public async Task<Result<StorefrontLoyaltyRedeem>> RedeemLoyaltyAsync(
        string? bearerToken, int points, Guid orderId,
        string idempotencyKey, CancellationToken ct = default)
    {
        var result = await PostCustomerAsync<StorefrontLoyaltyRedeem>(
            "me/loyalty/redeem", bearerToken,
            new { points, orderId, idempotencyKey }, ct);
        return result ?? Result<StorefrontLoyaltyRedeem>.Failure(
            Errors.Validation("Loyalty redeem unavailable."));
    }

    public async Task ReverseLoyaltyAsync(string? bearerToken, int points,
        Guid orderId, string idempotencyKey, CancellationToken ct = default)
    {
        await PostCustomerAsync<StorefrontLoyaltyRedeem>(
            "me/loyalty/reverse", bearerToken,
            new { points, orderId, idempotencyKey }, ct);
    }

    private async Task<Result<T>?> PostCustomerAsync<T>(string path,
        string? bearerToken, object body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(bearerToken)) return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"{Trim(options.CustomerBaseUrl)}/api/storefront/{path}");
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", bearerToken);
            request.Content = JsonContent.Create(body, options: Json);
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                return Result<T>.Failure((int)response.StatusCode == 409
                    ? Errors.Conflict("Loyalty conflict.")
                    : Errors.Validation("Customer loyalty unavailable."));
            var value = await response.Content.ReadFromJsonAsync<T>(Json, ct);
            return value is null ? null : Result<T>.Success(value);
        }
        catch (Exception ex) when (ex is HttpRequestException
            or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    private async Task<T?> GetAsync<T>(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            return default;
        }

        return await response.Content.ReadFromJsonAsync<T>(Json, ct);
    }

    private static string Trim(string baseUrl) => baseUrl.TrimEnd('/');
}
