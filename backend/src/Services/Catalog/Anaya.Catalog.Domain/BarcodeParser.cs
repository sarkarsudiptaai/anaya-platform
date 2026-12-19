namespace Anaya.Catalog.Domain;

/// <summary>
/// Embedded weight/price barcode parsing (S-E2.13). Variable-measure
/// EAN-13: PP IIIII VVVVV C — 2-digit prefix (20–29), 5-digit item
/// reference (the PLU), 5-digit value, check digit. Adopted defaults
/// (reversible, store-configurable in a later slice): prefix 21 = weight
/// in grams, prefix 22 = price in paise; other 2x prefixes resolve the
/// item only. This is a generic retail convention, not a vendor claim.
/// </summary>
public sealed record EmbeddedBarcode(string Prefix, string ItemReference,
    string Kind, decimal? Quantity, decimal? EmbeddedPrice)
{
    public const string Weight = "WEIGHT";
    public const string Price = "PRICE";
    public const string ItemOnly = "ITEM_ONLY";
}

public static class BarcodeParser
{
    public static bool TryParseEmbedded(string? code, out EmbeddedBarcode? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(code)) return false;
        var digits = code.Trim();
        if (digits.Length != 13 || !digits.All(char.IsDigit)) return false;
        var prefix = digits[..2];
        if (prefix[0] != '2') return false;
        if (!HasValidEan13CheckDigit(digits)) return false;
        var itemRef = digits.Substring(2, 5);
        var value = int.Parse(digits.Substring(7, 5));
        parsed = prefix switch
        {
            "21" => new EmbeddedBarcode(prefix, itemRef, EmbeddedBarcode.Weight,
                value / 1000m, null),
            "22" => new EmbeddedBarcode(prefix, itemRef, EmbeddedBarcode.Price,
                null, value / 100m),
            _ => new EmbeddedBarcode(prefix, itemRef, EmbeddedBarcode.ItemOnly, null, null),
        };
        return true;
    }

    public static bool HasValidEan13CheckDigit(string digits)
    {
        if (digits.Length != 13 || !digits.All(char.IsDigit)) return false;
        var sum = 0;
        for (var i = 0; i < 12; i++)
            sum += (digits[i] - '0') * (i % 2 == 0 ? 1 : 3);
        var check = (10 - sum % 10) % 10;
        return check == digits[12] - '0';
    }

    /// <summary>Build a variable-measure barcode (tests / label printing).</summary>
    public static string BuildEmbedded(string prefix, string itemReference, int value)
    {
        var body = $"{prefix}{itemReference.PadLeft(5, '0')}{value:D5}";
        var sum = 0;
        for (var i = 0; i < 12; i++)
            sum += (body[i] - '0') * (i % 2 == 0 ? 1 : 3);
        return body + ((10 - sum % 10) % 10);
    }
}
