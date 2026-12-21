using System.Text.Json;
using Anaya.Customer.Application.Cqrs;
using Anaya.Customer.Domain;
using Anaya.Shared.Kernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Anaya.Customer.Application;

/// <summary>
/// Storefront own-data handlers (C6/G5). Every query is pinned to the
/// customer id from the validated customer JWT (passed in by the
/// controller filter) plus the tenant query filter — another customer's
/// row is indistinguishable from a missing one (404). Addresses reuse the
/// existing customer_addresses table: structured fields live in its jsonb
/// Address document, AddressType carries HOME/WORK/OTHER derived from the
/// label (original label preserved inside the JSON).
/// </summary>
public sealed record StorefrontMeResponse(Guid Id, string? Phone, string FullName, string? Email);

public sealed record StorefrontLoyaltyResponse(
    int PointsBalance, string? TierName, int ExpiringPoints, DateTimeOffset? ExpiringOn);

public sealed record StorefrontAddressResponse(
    Guid Id, string Label, string FullName, string? Phone, string Line1,
    string? Line2, string City, string State, string Pincode, bool IsDefault);

public sealed record StorefrontAddressRequest(
    string? Label, string? FullName, string? Phone, string? Line1,
    string? Line2, string? City, string? State, string? Pincode, bool IsDefault);

public sealed record GetStorefrontMeQuery(Guid CustomerId) : IQuery<StorefrontMeResponse>;
public sealed record GetStorefrontLoyaltyQuery(Guid CustomerId) : IQuery<StorefrontLoyaltyResponse>;
public sealed record ListStorefrontAddressesQuery(Guid CustomerId)
    : IQuery<IReadOnlyList<StorefrontAddressResponse>>;
public sealed record CreateStorefrontAddressCommand(Guid CustomerId, StorefrontAddressRequest Request)
    : ICommand<StorefrontAddressResponse>;
public sealed record UpdateStorefrontAddressCommand(
    Guid CustomerId, Guid AddressId, StorefrontAddressRequest Request)
    : ICommand<StorefrontAddressResponse>;
public sealed record DeleteStorefrontAddressCommand(Guid CustomerId, Guid AddressId) : ICommand;

public sealed class GetStorefrontMeQueryHandler(ICustomerDbContext db)
    : IRequestHandler<GetStorefrontMeQuery, Result<StorefrontMeResponse>>
{
    public async Task<Result<StorefrontMeResponse>> Handle(
        GetStorefrontMeQuery query, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == query.CustomerId
                && c.Status == Domain.Customer.Active, ct);
        return customer is null
            ? Result<StorefrontMeResponse>.Failure(Errors.NotFound("Customer"))
            : Result<StorefrontMeResponse>.Success(new StorefrontMeResponse(
                customer.Id, customer.Phone, customer.FullName, customer.Email));
    }
}

public sealed class GetStorefrontLoyaltyQueryHandler(ICustomerDbContext db)
    : IRequestHandler<GetStorefrontLoyaltyQuery, Result<StorefrontLoyaltyResponse>>
{
    public async Task<Result<StorefrontLoyaltyResponse>> Handle(
        GetStorefrontLoyaltyQuery query, CancellationToken ct)
    {
        var account = await db.LoyaltyAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.CustomerId == query.CustomerId, ct);
        if (account is null)
        {
            return Result<StorefrontLoyaltyResponse>.Success(
                new StorefrontLoyaltyResponse(0, null, 0, null));
        }

        var now = DateTimeOffset.UtcNow;
        var lots = await db.LoyaltyPointsLots.AsNoTracking()
            .Where(l => l.LoyaltyAccountId == account.Id
                && l.RemainingPoints > 0 && l.ExpiresAt > now)
            .OrderBy(l => l.ExpiresAt)
            .ToListAsync(ct);
        // Expiring = points in lots expiring on the earliest expiry date.
        var earliest = lots.FirstOrDefault()?.ExpiresAt;
        var expiring = earliest is null
            ? 0
            : lots.Where(l => l.ExpiresAt.Date == earliest.Value.Date)
                .Sum(l => l.RemainingPoints);
        return Result<StorefrontLoyaltyResponse>.Success(new StorefrontLoyaltyResponse(
            account.PointsBalance, account.Tier, expiring, earliest));
    }
}

public sealed class ListStorefrontAddressesQueryHandler(ICustomerDbContext db)
    : IRequestHandler<ListStorefrontAddressesQuery,
        Result<IReadOnlyList<StorefrontAddressResponse>>>
{
    public async Task<Result<IReadOnlyList<StorefrontAddressResponse>>> Handle(
        ListStorefrontAddressesQuery query, CancellationToken ct)
    {
        var addresses = await db.CustomerAddresses.AsNoTracking()
            .Where(a => a.CustomerId == query.CustomerId)
            .OrderByDescending(a => a.IsDefault).ThenBy(a => a.CreatedAt)
            .ToListAsync(ct);
        return Result<IReadOnlyList<StorefrontAddressResponse>>.Success(
            addresses.Select(StorefrontAddressMapper.ToResponse).ToList());
    }
}

public sealed class CreateStorefrontAddressCommandHandler(
    ICustomerDbContext db, CustomerIdentityOptions identity)
    : IRequestHandler<CreateStorefrontAddressCommand, Result<StorefrontAddressResponse>>
{
    public async Task<Result<StorefrontAddressResponse>> Handle(
        CreateStorefrontAddressCommand cmd, CancellationToken ct)
    {
        var check = StorefrontAddressMapper.Validate(cmd.Request, identity);
        if (check.IsFailure)
        {
            return Result<StorefrontAddressResponse>.Failure(check.Error!);
        }

        var customerExists = await db.Customers.AsNoTracking()
            .AnyAsync(c => c.Id == cmd.CustomerId
                && c.Status == Domain.Customer.Active, ct);
        if (!customerExists)
        {
            return Result<StorefrontAddressResponse>.Failure(Errors.NotFound("Customer"));
        }

        var isFirst = !await db.CustomerAddresses.AsNoTracking()
            .AnyAsync(a => a.CustomerId == cmd.CustomerId, ct);
        var makeDefault = cmd.Request.IsDefault || isFirst;
        if (makeDefault)
        {
            await StorefrontAddressMapper.ClearDefaultsAsync(db, cmd.CustomerId, null, ct);
        }

        var created = CustomerAddress.Create(cmd.CustomerId,
            StorefrontAddressMapper.AddressTypeFor(cmd.Request.Label),
            StorefrontAddressMapper.ToJson(cmd.Request, check.Value), makeDefault);
        if (created.IsFailure)
        {
            return Result<StorefrontAddressResponse>.Failure(created.Error!);
        }

        db.CustomerAddresses.Add(created.Value!);
        await db.SaveChangesAsync(ct);
        return Result<StorefrontAddressResponse>.Success(
            StorefrontAddressMapper.ToResponse(created.Value!));
    }
}

public sealed class UpdateStorefrontAddressCommandHandler(
    ICustomerDbContext db, CustomerIdentityOptions identity)
    : IRequestHandler<UpdateStorefrontAddressCommand, Result<StorefrontAddressResponse>>
{
    public async Task<Result<StorefrontAddressResponse>> Handle(
        UpdateStorefrontAddressCommand cmd, CancellationToken ct)
    {
        var check = StorefrontAddressMapper.Validate(cmd.Request, identity);
        if (check.IsFailure)
        {
            return Result<StorefrontAddressResponse>.Failure(check.Error!);
        }

        // Own-data pin: another customer's address id is a 404.
        var address = await db.CustomerAddresses
            .FirstOrDefaultAsync(a => a.Id == cmd.AddressId
                && a.CustomerId == cmd.CustomerId, ct);
        if (address is null)
        {
            return Result<StorefrontAddressResponse>.Failure(Errors.NotFound("Address"));
        }

        if (cmd.Request.IsDefault)
        {
            await StorefrontAddressMapper.ClearDefaultsAsync(
                db, cmd.CustomerId, cmd.AddressId, ct);
        }

        var updated = address.Update(
            StorefrontAddressMapper.AddressTypeFor(cmd.Request.Label),
            StorefrontAddressMapper.ToJson(cmd.Request, check.Value),
            cmd.Request.IsDefault);
        if (updated.IsFailure)
        {
            return Result<StorefrontAddressResponse>.Failure(updated.Error!);
        }

        await db.SaveChangesAsync(ct);
        return Result<StorefrontAddressResponse>.Success(
            StorefrontAddressMapper.ToResponse(address));
    }
}

public sealed class DeleteStorefrontAddressCommandHandler(ICustomerDbContext db)
    : IRequestHandler<DeleteStorefrontAddressCommand, Result>
{
    public async Task<Result> Handle(DeleteStorefrontAddressCommand cmd, CancellationToken ct)
    {
        var address = await db.CustomerAddresses
            .FirstOrDefaultAsync(a => a.Id == cmd.AddressId
                && a.CustomerId == cmd.CustomerId, ct);
        if (address is null)
        {
            return Result.Failure(Errors.NotFound("Address"));
        }

        db.CustomerAddresses.Remove(address);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class StorefrontAddressMapper
{
    /// <summary>Validates and returns the normalised phone (or null).</summary>
    public static Result<string?> Validate(
        StorefrontAddressRequest request, CustomerIdentityOptions identity)
    {
        if (string.IsNullOrWhiteSpace(request.FullName)
            || string.IsNullOrWhiteSpace(request.Line1)
            || string.IsNullOrWhiteSpace(request.City)
            || string.IsNullOrWhiteSpace(request.State)
            || string.IsNullOrWhiteSpace(request.Pincode))
        {
            return Result<string?>.Failure(Errors.Validation(
                "fullName, line1, city, state and pincode are required."));
        }

        var pincode = request.Pincode.Trim();
        if (pincode.Length != 6 || !pincode.All(char.IsDigit))
        {
            return Result<string?>.Failure(Errors.Validation(
                "pincode must be 6 digits."));
        }

        if (string.IsNullOrWhiteSpace(request.Phone))
        {
            return Result<string?>.Success(null);
        }

        var phone = PhoneNumber.Normalize(request.Phone,
            identity.DefaultCountryCode, identity.NationalNumberLength);
        return phone.IsFailure
            ? Result<string?>.Failure(phone.Error!)
            : Result<string?>.Success(phone.Value);
    }

    public static string AddressTypeFor(string? label) =>
        (label ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "HOME" => CustomerAddress.Home,
            "WORK" => CustomerAddress.Work,
            _ => CustomerAddress.Other,
        };

    public static string ToJson(StorefrontAddressRequest r, string? normalisedPhone) =>
        JsonSerializer.Serialize(new Dictionary<string, string?>
        {
            ["label"] = string.IsNullOrWhiteSpace(r.Label) ? "Home" : r.Label.Trim(),
            ["fullName"] = r.FullName!.Trim(),
            ["phone"] = normalisedPhone,
            ["line1"] = r.Line1!.Trim(),
            ["line2"] = string.IsNullOrWhiteSpace(r.Line2) ? null : r.Line2.Trim(),
            ["city"] = r.City!.Trim(),
            ["state"] = r.State!.Trim(),
            ["pincode"] = r.Pincode!.Trim(),
        });

    public static StorefrontAddressResponse ToResponse(CustomerAddress address)
    {
        var fields = new Dictionary<string, string?>();
        try
        {
            using var doc = JsonDocument.Parse(address.Address);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    fields[property.Name] = property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString()
                        : null;
                }
            }
        }
        catch (JsonException)
        {
            // Legacy free-text address document: surface it as line1.
            fields["line1"] = address.Address;
        }

        string Field(string name, string fallback = "") =>
            fields.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
                ? value!
                : fallback;
        return new StorefrontAddressResponse(
            address.Id,
            Field("label", address.AddressType),
            Field("fullName"),
            fields.TryGetValue("phone", out var phone) ? phone : null,
            Field("line1"),
            fields.TryGetValue("line2", out var line2) ? line2 : null,
            Field("city"), Field("state"), Field("pincode"),
            address.IsDefault);
    }

    public static async Task ClearDefaultsAsync(
        ICustomerDbContext db, Guid customerId, Guid? exceptAddressId, CancellationToken ct)
    {
        var defaults = await db.CustomerAddresses
            .Where(a => a.CustomerId == customerId && a.IsDefault
                && (exceptAddressId == null || a.Id != exceptAddressId.Value))
            .ToListAsync(ct);
        foreach (var existing in defaults)
        {
            existing.SetDefault(false);
        }
    }
}
