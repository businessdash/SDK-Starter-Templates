using BusinessDash.Forms;
using static BusinessDash.Sdk.Tests.Forms.Parity;

namespace BusinessDash.Sdk.Tests.Forms;

/// <summary>
/// Replays <c>forms-parity.json</c>: inputs run through the TypeScript
/// forms-core by <c>sdk/scripts/gen-native-forms.ts</c>, with the answers TS
/// gave. Every case here must agree, or the native renderer would tell a
/// visitor something the web renderer and the server don't.
/// </summary>
public class FormsParityTests
{
    private static readonly BdJson Fixtures = Load("forms-parity.json");
    private static readonly BdBusinessFunction Quote = Function("fn1", "quote", Fixtures["fnDef"]!);

    private static BdBusinessFunction Function(string id, string slug, BdJson raw) => new(
        id, slug, FormsJson.Read<List<BdBusinessFunction.Input>>(raw["inputs"]!), FormsJson.Read<List<BdBusinessFunction.Output>>(raw["outputs"]!));

    private static Dictionary<string, BdJson?> Values(BdJson? json) =>
        json?.ObjectValue?.ToDictionary(pair => pair.Key, pair => (BdJson?)pair.Value) ?? [];

    [Fact]
    public void NumberToString()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "numberStrings"))
        {
            var got = BdJS.String(Untag(c["input"])!.DoubleValue!.Value);
            misses.Expect(got == c["output"]!.StringValue, () => $"String({Show(c["input"])}) = {got}, TS {c["output"]}");
        }

        misses.Check();
    }

    [Fact]
    public void StringToNumber()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "numberParses"))
        {
            var got = BdJS.Number(c["input"]!.StringValue!);
            misses.Expect(Same(got, Untag(c["output"])), () => $"Number({c["input"]}) = {got}, TS {Show(c["output"])}");
        }

        misses.Check();
    }

    [Fact]
    public void ToFixed()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "toFixed"))
        {
            var got = BdJS.ToFixed(c["input"]!.DoubleValue!.Value, (int)c["decimals"]!.DoubleValue!.Value);
            misses.Expect(got == c["output"]!.StringValue, () => $"({c["input"]}).toFixed({c["decimals"]}) = {got}, TS {c["output"]}");
        }

        misses.Check();
    }

    [Fact]
    public void Formulas()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "formula"))
        {
            var source = c["src"]!.StringValue!;
            var functions = BdFormula.UserFunctions((c["functions"]?.ObjectValue ?? new Dictionary<string, BdJson>())
                .Select(pair => KeyValuePair.Create(pair.Key, Function(pair.Key, pair.Key, pair.Value))));
            var got = BdFormula.Run(source, Values(c["vars"]), functions);
            var expected = c["result"]!;
            misses.Expect(
                expected["ok"] == BdJson.True
                    ? got.Ok && Same(got.Value, Untag(expected["value"]))
                    : got.Error == expected["error"]!.StringValue,
                () => $"{source} → {got}, TS {Show(expected)}");
        }

        misses.Check();
    }

    [Fact]
    public void Conditions()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "conditions"))
        {
            var data = new Dictionary<string, BdJson>();
            if (c["value"] is { } value) data["a"] = value;
            var got = BdFormRules.EvalCondition(FormsJson.Read<BdConditionRule>(c["rule"]!), data);
            misses.Expect(got == c["result"]!.BoolValue, () => $"{Show(c["rule"])} on {Show(c["value"])} = {got}");
        }

        misses.Check();
    }

    [Fact]
    public void Validation()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "validation"))
        {
            var field = BdFormField.FromJson(c["field"]!);
            var empty = BdFormRules.IsEmpty(field, c["value"]);
            misses.Expect(empty == c["empty"]!.BoolValue, () => $"isEmpty {field.Type} {Show(c["value"])} = {empty}");
            var reason = BdFormRules.ValidateValue(field, c["value"]);
            misses.Expect(reason == c["reason"]?.StringValue, () => $"validate {field.Type} {Show(c["value"])} = {reason}, TS {Show(c["reason"])}");
        }

        misses.Check();
    }

    [Fact]
    public void Trees()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "trees"))
        {
            var name = c["name"]!.StringValue;
            var fields = c["fields"]!.ArrayValue!.Select(BdFormField.FromJson).ToList();
            var data = c["data"]!.ObjectValue!;
            var missing = BdFormRules.FindMissingRequired(fields, data).Select(field => field.Id).ToList();
            misses.Expect(missing.SequenceEqual(c["missing"]!.StringArray), () => $"missing: {name} = {string.Join(',', missing)}, TS {Show(c["missing"])}");
            var seed = new BdJson.Obj(BdFormRules.SeedInitialData(fields));
            misses.Expect(SameKeys(seed, c["seed"]) && Same(seed, c["seed"]), () => $"seed: {name} = {Show(seed)}, TS {Show(c["seed"])}");
            var payload = new BdJson.Obj(BdFormRules.ToSubmissionPayload(fields, data));
            misses.Expect(SameKeys(payload, c["payload"]) && Same(payload, c["payload"]), () => $"payload: {name} = {Show(payload)}, TS {Show(c["payload"])}");
        }

        misses.Check();
    }

    private static bool SameKeys(BdJson a, BdJson? b) => a.ObjectValue!.Keys.ToHashSet().SetEquals(b!.ObjectValue!.Keys);

    [Fact]
    public void Units()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "units"))
        {
            var category = BdUnits.Category(c["category"]!.StringValue)!;
            var (value, unit) = (c["value"]!.DoubleValue!.Value, c["unit"]!.StringValue!);
            var inBase = BdUnits.ConvertToBase(value, unit, category);
            misses.Expect(Same(inBase is { } x ? x : null, c["base"]), () => $"base {value} {unit} = {inBase}, TS {Show(c["base"])}");
            var back = inBase is { } from ? BdUnits.ConvertFromBase(from, unit, category) : null;
            misses.Expect(Same(back is { } y ? y : null, c["back"]), () => $"back {value} {unit} = {back}, TS {Show(c["back"])}");
            var text = BdUnits.Format(value, unit, category);
            misses.Expect(text == c["formatted"]!.StringValue, () => $"format {value} {unit} = {text}, TS {c["formatted"]}");
        }

        misses.Check();
    }

    [Fact]
    public void Calculations()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "calculations"))
        {
            var got = BdCalculation.Compute(
                FormsJson.Read<BdCalculationConfig>(c["config"]!),
                id => c["values"]![id],
                new Dictionary<string, BdBusinessFunction> { ["fn1"] = Quote });
            var expected = c["result"]!;
            var label = Show(c["config"]);
            misses.Expect(got.Ok == expected["ok"]!.BoolValue, () => $"ok {label} = {got.Ok}");
            misses.Expect(Same(got.Value, expected["value"]), () => $"value {label} = {Show(got.Value)}, TS {Show(expected["value"])}");
            misses.Expect(got.Error == expected["error"]?.StringValue, () => $"error {label} = {got.Error}, TS {Show(expected["error"])}");
            if (expected["outputs"] is not { } outputs) continue;
            var ours = got.Outputs is null ? null : new BdJson.Obj(got.Outputs);
            misses.Expect(Same(ours, outputs), () => $"outputs {label} = {Show(ours)}, TS {Show(outputs)}");
        }

        misses.Check();
    }

    [Fact]
    public void BusinessFunctions()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "businessFunctions"))
        {
            var got = BdCalculation.RunFunction(Quote, Values(c["inputs"]));
            var expected = c["result"]!;
            var label = Show(c["inputs"]);
            misses.Expect(got.Ok == expected["ok"]!.BoolValue, () => $"ok {label} = {got.Ok}");
            var outputs = new BdJson.Obj(got.Outputs);
            misses.Expect(Same(outputs, expected["outputs"]), () => $"outputs {label} = {Show(outputs)}, TS {Show(expected["outputs"])}");
            var issues = expected["issues"]!.ArrayValue!
                .Select(i => $"{i["scope"]!.StringValue}/{i["key"]!.StringValue}: {i["reason"]!.StringValue}").ToList();
            misses.Expect(got.Issues.SequenceEqual(issues), () => $"issues {label} = {string.Join("; ", got.Issues)}, TS {string.Join("; ", issues)}");
        }

        misses.Check();
    }

    [Fact]
    public void CalculationFormat()
    {
        var misses = new Misses();
        foreach (var c in Cases(Fixtures, "calcFormat"))
        {
            var got = BdCalculation.Format(c["value"], FormsJson.Read<BdCalculationConfig.DisplayFormat>(c["display"]!));
            misses.Expect(got == c["output"]!.StringValue, () => $"{Show(c["value"])} = {got}, TS {c["output"]}");
        }

        misses.Check();
    }
}
