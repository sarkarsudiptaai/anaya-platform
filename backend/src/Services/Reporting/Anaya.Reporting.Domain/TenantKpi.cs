using Anaya.Shared.Kernel;

namespace Anaya.Reporting.Domain;

/// <summary>
/// Slice 11 tenant KPI/report definitions (S-E9.15): runtime-editable
/// formula over stored KPI components (e.g. "K08.netSales / K08.billCount"
/// or "netSales - returns"), custom dimensions including custom-attribute
/// codes (S-E9.1), and a stored export schedule. The schedule is data;
/// executing scheduled exports is the Slice 13/14 scheduler — export-now
/// (CSV) is provided so the definition is usable today, stated plainly.
/// </summary>
public sealed class TenantKpiDefinition : IAuditable
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Formula { get; private set; } = "";
    public List<string> Dimensions { get; private set; } = new();
    public string? Unit { get; private set; }
    public string? ExportSchedule { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
    public int Version { get; set; }
    private TenantKpiDefinition() { }

    public static Result<TenantKpiDefinition> Create(string code, string name, string formula,
        IReadOnlyList<string>? dimensions, string? unit, string? exportSchedule)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
            return Result<TenantKpiDefinition>.Failure(Errors.Validation("KPI code and name are required."));
        var check = KpiFormulaEngine.Validate(formula);
        if (check.IsFailure) return Result<TenantKpiDefinition>.Failure(check.Error!);
        return Result<TenantKpiDefinition>.Success(new TenantKpiDefinition
        {
            Code = code.Trim().ToUpperInvariant(), Name = name.Trim(), Formula = formula.Trim(),
            Dimensions = dimensions?.Select(d => d.Trim()).Where(d => d.Length > 0).Distinct().ToList() ?? new(),
            Unit = string.IsNullOrWhiteSpace(unit) ? null : unit.Trim(),
            ExportSchedule = string.IsNullOrWhiteSpace(exportSchedule) ? null : exportSchedule.Trim(),
        });
    }

    public Result Update(string name, string formula, IReadOnlyList<string>? dimensions,
        string? unit, string? exportSchedule)
    {
        var check = KpiFormulaEngine.Validate(formula);
        if (check.IsFailure) return check;
        Name = name.Trim(); Formula = formula.Trim();
        Dimensions = dimensions?.Select(d => d.Trim()).Where(d => d.Length > 0).Distinct().ToList() ?? new();
        Unit = string.IsNullOrWhiteSpace(unit) ? null : unit.Trim();
        ExportSchedule = string.IsNullOrWhiteSpace(exportSchedule) ? null : exportSchedule.Trim();
        return Result.Success();
    }
    public void Deactivate() => IsActive = false;
}

/// <summary>Safe arithmetic formula parser: numbers, identifiers
/// (component or KPI.component), + - * / and parentheses. No function
/// calls, no code execution. Division by zero fails closed with reason.</summary>
public static class KpiFormulaEngine
{
    public static Result Validate(string? formula)
    {
        if (string.IsNullOrWhiteSpace(formula))
            return Result.Failure(Errors.Validation("Formula is required."));
        try
        {
            var parser = new Parser(Tokenize(formula), null);
            parser.ParseExpression();
            parser.ExpectEnd();
            return Result.Success();
        }
        catch (FormatException ex) { return Result.Failure(Errors.Validation($"Formula invalid: {ex.Message}")); }
    }

    public static IReadOnlyList<string> Identifiers(string formula) =>
        Tokenize(formula).Where(t => t.Kind == "IDENT").Select(t => t.Text).Distinct().ToList();

    public static Result<decimal> Evaluate(string formula, IReadOnlyDictionary<string, decimal> values)
    {
        try
        {
            var parser = new Parser(Tokenize(formula), values);
            var result = parser.ParseExpression();
            parser.ExpectEnd();
            return Result<decimal>.Success(result);
        }
        catch (FormatException ex) { return Result<decimal>.Failure(Errors.Validation(ex.Message)); }
        catch (DivideByZeroException) { return Result<decimal>.Failure(Errors.Validation("Formula divides by zero for this period.")); }
    }

    private sealed record Token(string Kind, string Text);
    private static List<Token> Tokenize(string formula)
    {
        var tokens = new List<Token>(); var i = 0;
        while (i < formula.Length)
        {
            var ch = formula[i];
            if (char.IsWhiteSpace(ch)) { i++; continue; }
            if ("+-*/()".Contains(ch)) { tokens.Add(new Token(ch.ToString(), ch.ToString())); i++; continue; }
            if (char.IsDigit(ch) || ch == '.')
            {
                var start = i;
                while (i < formula.Length && (char.IsDigit(formula[i]) || formula[i] == '.')) i++;
                tokens.Add(new Token("NUMBER", formula[start..i])); continue;
            }
            if (char.IsLetter(ch) || ch == '_')
            {
                var start = i;
                while (i < formula.Length && (char.IsLetterOrDigit(formula[i]) || formula[i] is '_' or '.')) i++;
                tokens.Add(new Token("IDENT", formula[start..i])); continue;
            }
            throw new FormatException($"unexpected character '{ch}'.");
        }
        return tokens;
    }

    private sealed class Parser(List<Token> tokens, IReadOnlyDictionary<string, decimal>? values)
    {
        private int _pos;
        private Token? Peek => _pos < tokens.Count ? tokens[_pos] : null;
        public void ExpectEnd()
        {
            if (Peek is not null) throw new FormatException($"unexpected '{Peek.Text}'.");
        }
        public decimal ParseExpression()
        {
            var value = ParseTerm();
            while (Peek?.Kind is "+" or "-")
            {
                var op = tokens[_pos++].Kind;
                var rhs = ParseTerm();
                value = op == "+" ? value + rhs : value - rhs;
            }
            return value;
        }
        private decimal ParseTerm()
        {
            var value = ParseFactor();
            while (Peek?.Kind is "*" or "/")
            {
                var op = tokens[_pos++].Kind;
                var rhs = ParseFactor();
                value = op == "*" ? value * rhs
                    : rhs == 0 ? throw new DivideByZeroException() : value / rhs;
            }
            return value;
        }
        private decimal ParseFactor()
        {
            var token = Peek ?? throw new FormatException("unexpected end of formula.");
            if (token.Kind == "-") { _pos++; return -ParseFactor(); }
            if (token.Kind == "(")
            {
                _pos++; var value = ParseExpression();
                if (Peek?.Kind != ")") throw new FormatException("missing closing parenthesis.");
                _pos++; return value;
            }
            _pos++;
            if (token.Kind == "NUMBER")
            {
                if (!decimal.TryParse(token.Text, System.Globalization.NumberStyles.Number,
                        System.Globalization.CultureInfo.InvariantCulture, out var number))
                    throw new FormatException($"'{token.Text}' is not a number.");
                return number;
            }
            if (token.Kind == "IDENT")
            {
                if (values is null) return 1m; // validation pass
                if (values.TryGetValue(token.Text, out var v)) return v;
                throw new FormatException($"component '{token.Text}' has no value for this period.");
            }
            throw new FormatException($"unexpected '{token.Text}'.");
        }
    }
}
