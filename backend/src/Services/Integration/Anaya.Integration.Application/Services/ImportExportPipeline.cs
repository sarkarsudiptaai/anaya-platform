using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Anaya.Integration.Application.Services;

/// <summary>
/// Slice 14 (S-E15.3): import/export pipeline core — pure, testable.
/// Import: CSV or JSON rows → mapping template (source field → target
/// field, incl. custom-attribute fields passed through as attr.*) →
/// per-entity validation → dry-run report / partial-commit decision.
/// Export: rows → CSV/JSON content + SHA-256 hash receipt.
/// Entity schemas are the master-data shapes the owning services accept;
/// committed rows stage in Integration and an event tells the owner to
/// apply them (no cross-service table writes).
/// </summary>
public static class ImportExportPipeline
{
    public sealed record FieldRule(string Field, bool Required, string Kind);
    public sealed record RowOutcome(int RowNumber,
        IReadOnlyDictionary<string, string> Mapped, string? Error)
    {
        public bool Valid => Error is null;
    }
    public sealed record ValidationReport(string EntityType, int Total,
        int Valid, int Invalid, IReadOnlyList<RowOutcome> Rows);

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<FieldRule>> Schemas =
        new Dictionary<string, IReadOnlyList<FieldRule>>(StringComparer.OrdinalIgnoreCase)
        {
            ["SKU"] = new[]
            {
                new FieldRule("code", true, "text"),
                new FieldRule("name", true, "text"),
                new FieldRule("hsnCode", false, "text"),
                new FieldRule("mrp", false, "money"),
                new FieldRule("barcode", false, "text"),
                new FieldRule("categoryCode", false, "text"),
                new FieldRule("uomCode", false, "text"),
                new FieldRule("makeOrBuy", false, "text"),
            },
            ["PRICE"] = new[]
            {
                new FieldRule("skuCode", true, "text"),
                new FieldRule("price", true, "money"),
                new FieldRule("effectiveFrom", false, "date"),
                // Slice C: ids/codes the Pricing applier resolves against.
                new FieldRule("skuId", false, "text"),
                new FieldRule("priceListCode", false, "text"),
                new FieldRule("mrp", false, "money"),
            },
            ["CUSTOMER"] = new[]
            {
                // Phone-first identity (D-3): normalised mobile is the key.
                new FieldRule("phone", true, "phone"),
                new FieldRule("name", false, "text"),
            },
            ["SUPPLIER"] = new[]
            {
                new FieldRule("code", true, "text"),
                new FieldRule("name", true, "text"),
                new FieldRule("gstin", false, "text"),
                new FieldRule("paymentTerms", false, "text"),
            },
            ["OPENING_STOCK"] = new[]
            {
                new FieldRule("skuCode", true, "text"),
                new FieldRule("storeCode", true, "text"),
                new FieldRule("qty", true, "qty"),
                new FieldRule("unitCost", false, "money"),
                // Slice A: ids the Inventory applier posts against
                // (codes alone cannot resolve across services).
                new FieldRule("skuId", false, "text"),
                new FieldRule("storeId", false, "text"),
            },
        };

    /// <summary>Parses CSV (header row, quoted fields) or a JSON array of objects.</summary>
    public static IReadOnlyList<Dictionary<string, string>> ParseRows(
        string format, string content)
    {
        if (string.Equals(format, "JSON", StringComparison.OrdinalIgnoreCase))
        {
            using var doc = JsonDocument.Parse(content);
            var rows = new List<Dictionary<string, string>>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in el.EnumerateObject())
                    row[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                        ? prop.Value.GetString() ?? string.Empty
                        : prop.Value.GetRawText();
                rows.Add(row);
            }
            return rows;
        }
        return ParseCsv(content);
    }

    public static IReadOnlyList<Dictionary<string, string>> ParseCsv(string content)
    {
        var lines = SplitCsvRecords(content ?? string.Empty)
            .Where(l => l.Any(c => !string.IsNullOrWhiteSpace(c))).ToList();
        if (lines.Count == 0) return Array.Empty<Dictionary<string, string>>();
        var headers = lines[0].Select(h => h.Trim()).ToList();
        var rows = new List<Dictionary<string, string>>();
        foreach (var cells in lines.Skip(1))
        {
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < headers.Count; i++)
                row[headers[i]] = i < cells.Count ? cells[i].Trim() : string.Empty;
            rows.Add(row);
        }
        return rows;
    }

    private static IEnumerable<List<string>> SplitCsvRecords(string content)
    {
        var record = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < content.Length; i++)
        {
            var c = content[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < content.Length && content[i + 1] == '"')
                { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { record.Add(cell.ToString()); cell.Clear(); }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < content.Length && content[i + 1] == '\n') i++;
                record.Add(cell.ToString()); cell.Clear();
                yield return record; record = new List<string>();
            }
            else cell.Append(c);
        }
        if (cell.Length > 0 || record.Count > 0)
        { record.Add(cell.ToString()); yield return record; }
    }

    /// <summary>Applies the mapping template (source→target). Unmapped
    /// attr.* fields pass through (custom attributes, S-E9.1).</summary>
    public static Dictionary<string, string> ApplyMapping(
        IReadOnlyDictionary<string, string> row,
        IReadOnlyDictionary<string, string>? mapping)
    {
        var mapped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in row)
        {
            if (mapping is not null && mapping.TryGetValue(key, out var target))
                mapped[target] = value;
            else if (mapping is null || key.StartsWith("attr.", StringComparison.OrdinalIgnoreCase))
                mapped[key] = value;
        }
        return mapped;
    }

    public static ValidationReport Validate(string entityType,
        IReadOnlyList<Dictionary<string, string>> rows,
        IReadOnlyDictionary<string, string>? mapping)
    {
        var type = (entityType ?? string.Empty).Trim().ToUpperInvariant();
        if (!Schemas.TryGetValue(type, out var schema))
            return new ValidationReport(type, rows.Count, 0, rows.Count,
                rows.Select((r, i) => new RowOutcome(i + 1, ApplyMapping(r, mapping),
                    $"Unknown entity type '{entityType}'. Known: {string.Join(", ", Schemas.Keys)}.")).ToList());
        var outcomes = new List<RowOutcome>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < rows.Count; i++)
        {
            var mapped = ApplyMapping(rows[i], mapping);
            var error = ValidateRow(schema, mapped);
            if (error is null)
            {
                // Duplicate natural key inside one file is a row error.
                var keyField = schema[0].Field;
                if (mapped.TryGetValue(keyField, out var key)
                    && !seenKeys.Add(NormaliseKey(type, key)))
                    error = $"Duplicate {keyField} '{key}' in this file.";
            }
            outcomes.Add(new RowOutcome(i + 1, mapped, error));
        }
        return new ValidationReport(type, outcomes.Count,
            outcomes.Count(o => o.Valid), outcomes.Count(o => !o.Valid), outcomes);
    }

    private static string NormaliseKey(string type, string key)
        => type == "CUSTOMER" ? NormalisePhone(key) : key.Trim();

    /// <summary>Phone-first normalisation: digits, drop 91/0 prefix.</summary>
    public static string NormalisePhone(string phone)
    {
        var digits = new string((phone ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digits.Length == 12 && digits.StartsWith("91")) digits = digits[2..];
        if (digits.Length == 11 && digits.StartsWith('0')) digits = digits[1..];
        return digits;
    }

    private static string? ValidateRow(IReadOnlyList<FieldRule> schema,
        IReadOnlyDictionary<string, string> row)
    {
        foreach (var rule in schema)
        {
            row.TryGetValue(rule.Field, out var value);
            if (string.IsNullOrWhiteSpace(value))
            {
                if (rule.Required) return $"{rule.Field} is required.";
                continue;
            }
            var error = rule.Kind switch
            {
                "money" when !decimal.TryParse(value, NumberStyles.Number,
                    CultureInfo.InvariantCulture, out var m) || m < 0
                    => $"{rule.Field} must be a non-negative amount.",
                "qty" when !decimal.TryParse(value, NumberStyles.Number,
                    CultureInfo.InvariantCulture, out var q) || q < 0
                    => $"{rule.Field} must be a non-negative quantity (negative stock is disallowed).",
                "date" when !DateOnly.TryParse(value, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out _)
                    => $"{rule.Field} must be a date (yyyy-MM-dd).",
                "phone" when NormalisePhone(value).Length != 10
                    => $"{rule.Field} must be a 10-digit mobile number.",
                _ => null,
            };
            if (error is not null) return error;
        }
        return null;
    }

    /// <summary>Partial-commit decision: which valid rows may commit.</summary>
    public static int CommittableCount(ValidationReport report,
        string commitPolicy, bool dryRun)
    {
        if (dryRun) return 0;
        return string.Equals(commitPolicy, "ALL_OR_NOTHING",
                StringComparison.OrdinalIgnoreCase) && report.Invalid > 0
            ? 0
            : report.Valid;
    }

    public static string ToCsv(IReadOnlyList<IReadOnlyDictionary<string, string>> rows)
    {
        if (rows.Count == 0) return string.Empty;
        var headers = rows.SelectMany(r => r.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(Escape)));
        foreach (var row in rows)
            sb.AppendLine(string.Join(",", headers.Select(h =>
                Escape(row.TryGetValue(h, out var v) ? v : string.Empty))));
        return sb.ToString();
    }

    private static string Escape(string value)
        => value.Contains(',') || value.Contains('"') || value.Contains('\n')
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;

    public static string ContentHash(string content)
        => Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(content ?? string.Empty))).ToLowerInvariant();
}
