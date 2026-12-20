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

/// <summary>
/// GS1 element-string parsing (Slice 7, S-E6.1/S-E6.2): the AIs a retail
/// handheld actually meets — (01) GTIN-14, (10) batch/lot, (17) expiry
/// YYMMDD, (21) serial, (310n) net weight kg with n decimals, (37) count.
/// Accepts the parenthesised human-readable form and the raw form with
/// FNC1 (GS, U+001D) separators. Unknown AIs stop the parse with what was
/// read so far — never a guessed field. This is the GS1 standard, not a
/// vendor claim.
/// </summary>
public sealed record Gs1Barcode(string? Gtin, string? BatchLot,
    DateOnly? ExpiryDate, string? Serial, decimal? NetWeightKg,
    decimal? Count, string Raw);

public static class Gs1Parser
{
    private static readonly Dictionary<string, int> FixedLengths = new()
    {
        ["01"] = 14, ["17"] = 6, ["15"] = 6, ["11"] = 6,
    };

    public static bool TryParse(string? code, out Gs1Barcode? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(code)) return false;
        var raw = code.Trim();
        // Strip a symbology identifier prefix (]C1 GS1-128, ]d2 DataMatrix,
        // ]Q3 QR) that wedge/BT scanners may prepend.
        if (raw.Length > 3 && raw[0] == ']') raw = raw[3..];
        string? gtin = null, lot = null, serial = null;
        DateOnly? expiry = null;
        decimal? weight = null, count = null;
        var found = false;

        if (raw.Contains('('))
        {
            var i = 0;
            while (i < raw.Length)
            {
                if (raw[i] != '(') { if (!found) return false; parsed = Finish(); return parsed is not null; }
                var close = raw.IndexOf(')', i);
                if (close < 0) return false;
                var ai = raw.Substring(i + 1, close - i - 1);
                var next = raw.IndexOf('(', close + 1);
                var value = next < 0
                    ? raw[(close + 1)..]
                    : raw.Substring(close + 1, next - close - 1);
                if (!Apply(ai, value.Trim())) return false;
                found = true;
                i = next < 0 ? raw.Length : next;
            }
            parsed = Finish(); return parsed is not null;
        }

        // Raw form: fixed-length AIs consume their length; variable AIs run
        // to the FNC1 separator (GS) or end of string.
        var pos = 0;
        while (pos < raw.Length)
        {
            if (raw[pos] == '\u001d') { pos++; continue; }
            if (pos + 2 > raw.Length) break;
            var ai = raw.Substring(pos, 2);
            if (ai == "31" && pos + 4 <= raw.Length && raw.Substring(pos, 3) == "310")
            {
                var decimals = raw[pos + 3] - '0';
                if (decimals is < 0 or > 5 || pos + 10 > raw.Length) return false;
                if (!Apply("310" + decimals, raw.Substring(pos + 4, 6))) return false;
                found = true;
                pos += 10;
                continue;
            }
            if (FixedLengths.TryGetValue(ai, out var len))
            {
                if (pos + 2 + len > raw.Length) return false;
                if (!Apply(ai, raw.Substring(pos + 2, len))) return false;
                found = true;
                pos += 2 + len;
                continue;
            }
            if (ai is "10" or "21" or "37")
            {
                var end = raw.IndexOf('\u001d', pos + 2);
                var value = end < 0 ? raw[(pos + 2)..]
                    : raw.Substring(pos + 2, end - pos - 2);
                if (!Apply(ai, value)) return false;
                found = true;
                pos = end < 0 ? raw.Length : end + 1;
                continue;
            }
            break; // unknown AI: stop, keep what was read
        }
        parsed = Finish(); return parsed is not null;

        Gs1Barcode? Finish() =>
            found && gtin is not null
                ? new Gs1Barcode(gtin, lot, expiry, serial, weight, count, raw)
                : null;

        bool Apply(string ai, string value)
        {
            switch (ai)
            {
                case "01":
                    if (value.Length != 14 || !value.All(char.IsDigit)) return false;
                    gtin = value; return true;
                case "10": lot = value; return value.Length > 0;
                case "21": serial = value; return value.Length > 0;
                case "17":
                case "15":
                    if (value.Length != 6 || !value.All(char.IsDigit)) return false;
                    var yy = int.Parse(value[..2]);
                    var mm = int.Parse(value.Substring(2, 2));
                    var dd = int.Parse(value.Substring(4, 2));
                    if (mm is < 1 or > 12) return false;
                    // GS1: DD=00 means last day of the month.
                    var year = 2000 + yy;
                    var day = dd == 0 ? DateTime.DaysInMonth(year, mm) : dd;
                    if (day > DateTime.DaysInMonth(year, mm)) return false;
                    expiry = new DateOnly(year, mm, day); return true;
                case "37":
                    if (!decimal.TryParse(value, out var c)) return false;
                    count = c; return true;
                default:
                    if (ai.Length == 4 && ai.StartsWith("310")
                        && value.All(char.IsDigit) && value.Length == 6)
                    {
                        var decimals = ai[3] - '0';
                        weight = int.Parse(value) / (decimal)Math.Pow(10, decimals);
                        return true;
                    }
                    return false;
            }
        }
    }

    /// <summary>GTIN-14 → the EAN-13 a SKU barcode usually carries
    /// (drop the packaging indicator digit when it is 0).</summary>
    public static string? GtinToEan13(string? gtin) =>
        gtin is { Length: 14 } && gtin[0] == '0' ? gtin[1..] : null;
}
