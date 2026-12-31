using System.Text.RegularExpressions;

namespace BusinessDash.Forms;

/// <summary>
/// <c>calculation</c> fields and business functions: ports of forms-core's
/// <c>calculation.ts</c> and <c>business-function.ts</c>.
/// </summary>
public static partial class BdCalculation
{
    public sealed record Outcome(bool Ok, BdJson? Value, IReadOnlyDictionary<string, BdJson>? Outputs, string? Error);

    /// <param name="Issues"><c>scope/key: reason</c> per problem.</param>
    public sealed record FunctionRun(bool Ok, IReadOnlyDictionary<string, BdJson> Outputs, IReadOnlyList<string> Issues);

    /// <summary>
    /// A form value as a formula input: blank is "no value", an array reads as
    /// its comma-joined text, everything else passes through.
    /// </summary>
    private static BdJson? FormulaValue(BdJson? raw) =>
        BdJson.IsBlank(raw) ? null : raw is BdJson.Arr ? BdJS.String(raw) : raw;

    public static Outcome Compute(
        BdCalculationConfig config,
        Func<string, BdJson?> resolve,
        IReadOnlyDictionary<string, BdBusinessFunction>? functionsById = null,
        IReadOnlyDictionary<string, BdFormula.UserFunction>? userFunctions = null)
    {
        var bindings = config.InputMap ?? [];
        var values = new Dictionary<string, BdJson?>();
        if (config.Mode == "function")
        {
            if (config.FunctionId is null || functionsById?.GetValueOrDefault(config.FunctionId) is not { } definition)
            {
                return new Outcome(false, null, null, "Referenced function not found.");
            }

            foreach (var binding in bindings) values[binding.Variable] = resolve(binding.FieldId);
            var run = RunFunction(definition, values, userFunctions);
            var key = config.OutputKey ?? definition.Outputs.FirstOrDefault()?.Key;
            var value = key is null ? null : run.Outputs.GetValueOrDefault(key);
            return new Outcome(run.Ok, value, run.Outputs, run.Ok ? null : string.Join("; ", run.Issues));
        }

        var formula = BdJS.Trim(config.Formula ?? "");
        if (formula.Length == 0) return new Outcome(false, null, null, "No formula.");
        foreach (var binding in bindings) values[binding.Variable] = FormulaValue(resolve(binding.FieldId));
        var result = BdFormula.Run(formula, values, userFunctions);
        return new Outcome(result.Ok, result.Value, null, result.Error);
    }

    /// <summary>Prefix + value + suffix, with fixed decimals for numbers.</summary>
    public static string Format(BdJson? value, BdCalculationConfig.DisplayFormat? display)
    {
        if (value is null || value.IsNull) return "";
        var body = value switch
        {
            BdJson.Num n when display?.Decimals is { } decimals && double.IsFinite(n.Value) => BdJS.ToFixed(n.Value, decimals),
            BdJson.Obj or BdJson.Arr => value.ToJsonString(sortKeys: true),
            _ => BdJS.String(value),
        };
        return display?.Prefix + body + display?.Suffix;
    }

    // JS's `.` stops at any line break, and its `$` is the very end.
    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}(?:[T ][^\n\r\u2028\u2029]*)?\z")]
    private static partial Regex IsoDate();

    /// <summary>An input as its declared type, or why it can't be.</summary>
    private static (BdJson? Value, string Reason) Coerce(BdJson value, string type)
    {
        switch (type)
        {
            case "any": return (value, "");
            case "object": return value is BdJson.Obj ? (value, "") : (null, "expected an object");
            case "number":
                var n = BdJS.Number(value);
                return double.IsNaN(n) ? (null, "not a number") : (n, "");
            case "boolean":
                if (value is BdJson.Bool) return (value, "");
                if (value == "true" || value == 1) return (true, "");
                if (value == "false" || value == 0) return (false, "");
                return (null, "not a boolean");
            case "date":
                var text = BdJS.String(value);
                return IsoDate().IsMatch(text) && BdDates.ParseInstant(text) is not null ? (text, "") : (null, "not a date");
            default: return (BdJS.String(value), "");
        }
    }

    private static bool Matches(BdJson value, string type) => type switch
    {
        "any" => true,
        "number" => value is BdJson.Num n && !double.IsNaN(n.Value),
        "text" => value is BdJson.Str,
        "boolean" => value is BdJson.Bool,
        "object" => value is BdJson.Obj,
        "date" => value is BdJson.Str s && IsoDate().IsMatch(s.Value),
        _ => false,
    };

    /// <summary>
    /// Run a business function: coerce and default its inputs, then evaluate
    /// each output in order (later outputs can read earlier ones), falling back
    /// where an output fails or comes out the wrong type.
    /// </summary>
    public static FunctionRun RunFunction(
        BdBusinessFunction definition,
        IReadOnlyDictionary<string, BdJson?> inputs,
        IReadOnlyDictionary<string, BdFormula.UserFunction>? userFunctions = null)
    {
        var issues = new List<string>();
        var variables = new Dictionary<string, BdJson?>();
        foreach (var input in definition.Inputs)
        {
            var value = inputs.GetValueOrDefault(input.Key);
            if (value is null || BdJson.IsBlank(value))
            {
                if (input.Default is not null) variables[input.Key] = input.Default;
                else if (input.Required == true) issues.Add($"input/{input.Key}: required value is missing");
                continue;
            }

            var (coerced, reason) = Coerce(value, input.Type);
            if (coerced is null) issues.Add($"input/{input.Key}: {reason}");
            else variables[input.Key] = coerced;
        }

        var outputs = new OrderedDictionary<string, BdJson>();
        foreach (var output in definition.Outputs)
        {
            var result = BdFormula.Run(output.Formula, variables, userFunctions);
            var fits = result.Value is { } found && Matches(found, output.Type);
            var value = fits ? result.Value : output.Fallback;
            if (value is null)
            {
                issues.Add($"output/{output.Key}: {result.Error ?? $"expected {output.Type}"}");
                continue;
            }

            outputs[output.Key] = value;
            variables[output.Key] = value;
        }

        return new FunctionRun(issues.Count == 0, outputs, issues);
    }
}
