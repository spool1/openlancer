using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;

namespace OpenLancer.Studio.Agent;

/// <summary>
/// One argument of a tool: its JSON Schema and its check. The help text of the schema comes from
/// <c>agent-tools.json</c>. The check runs before the handler, so a handler reads only values that fit the schema
/// (section 4, item 5 of the MCP1 design: servers must check the inputs).
/// </summary>
internal abstract class ToolParam(string name, bool required)
{
    public string Name { get; } = name;

    public bool Required { get; } = required;

    /// <summary>The schema of the value, without the help text.</summary>
    public abstract JsonObject Schema(string tool);

    /// <summary>What the value must be, for the error text, for example "a whole number from 1".</summary>
    public abstract string Expected { get; }

    /// <summary>True when the value fits the argument.</summary>
    public abstract bool Fits(JsonNode value);
}

/// <summary>A text, optionally one of a fixed set of words. A free text has at most <see cref="MaxLength"/>
/// characters, or the length that the argument gives. It can also have a pattern, for example the form of a new mission
/// name.</summary>
/// <param name="length">The most characters of a free text, for example of the text of an infocard.</param>
/// <param name="pattern">The regular expression that a free text must match, or null. The schema gives it, so it must
/// be a pattern of JSON Schema that .NET reads the same way.</param>
internal sealed class TextParam(string name, bool required, IReadOnlyList<string>? choices, string? fallback,
    int length = TextParam.MaxLength, string? pattern = null) : ToolParam(name, required)
{
    private readonly Regex? form = pattern == null ? null : new Regex(pattern, RegexOptions.CultureInvariant);

    /// <summary>The most characters of a free text. A reference, a name or a filter of the data is much shorter. The
    /// limit keeps the work of one call on the thread of the session small, for example the search for the closest
    /// names of a name that does not resolve.</summary>
    public const int MaxLength = 1024;

    public IReadOnlyList<string>? Choices { get; } = choices;

    /// <summary>The value when the call does not give the argument, or null.</summary>
    public string? Default { get; } = fallback;

    public override JsonObject Schema(string tool)
    {
        var schema = new JsonObject { ["type"] = "string" };
        if (Choices != null)
        {
            schema["enum"] = new JsonArray(Choices.Select(c => (JsonNode)c).ToArray());
        }
        else
        {
            schema["minLength"] = 1;
            schema["maxLength"] = length;
            if (pattern != null)
                schema["pattern"] = pattern;
        }
        if (Default != null)
            schema["default"] = Default;
        return schema;
    }

    public override string Expected => Choices != null ? "one of: " + string.Join(", ", Choices)
        : pattern != null ? $"a text of 1 to {length} characters that matches the pattern {pattern}"
        : $"a text of 1 to {length} characters";

    public override bool Fits(JsonNode value) =>
        value.GetValueKind() == JsonValueKind.String && value.GetValue<string>() is { Length: > 0 } text &&
        (Choices == null
            ? text.Length <= length && Matches(text)
            : Choices.Contains(text, StringComparer.Ordinal));

    /// <summary>True when the text has the pattern, or the argument has no pattern. In .NET, <c>$</c> also matches
    /// before a newline at the end, and in JSON Schema it does not. So the match must cover the whole text.</summary>
    private bool Matches(string text) =>
        form == null || form.Match(text) is { Success: true } match && match.Length == text.Length;
}

/// <summary>A whole number from a minimum, and up to a maximum when the argument has one.</summary>
/// <param name="fallback">The value when the call does not give the argument, for the schema and the help, or
/// null.</param>
/// <param name="required">True when the call must give the argument.</param>
/// <param name="maximum">The largest value, or null for no limit.</param>
internal sealed class WholeParam(string name, int minimum, int? fallback = null, bool required = false, int? maximum = null)
    : ToolParam(name, required)
{
    public int Minimum { get; } = minimum;

    /// <summary>The value when the call does not give the argument, or null.</summary>
    public int? Default { get; } = fallback;

    public override JsonObject Schema(string tool)
    {
        var schema = new JsonObject { ["type"] = "integer", ["minimum"] = Minimum };
        if (maximum is { } most)
            schema["maximum"] = most;
        if (Default is { } value)
            schema["default"] = value;
        return schema;
    }

    public override string Expected => maximum is { } most
        ? $"a whole number from {Minimum} to {most}"
        : $"a whole number from {Minimum}";

    public override bool Fits(JsonNode value) =>
        value.GetValueKind() == JsonValueKind.Number && value.AsValue().TryGetValue(out long number) && number >= Minimum &&
        number <= (maximum ?? long.MaxValue);
}

/// <summary>A number from a minimum, and up to a maximum when the argument has one. A minimum of
/// <see cref="double.NegativeInfinity"/> takes each number up to the maximum, for example a change of a time that can
/// be negative.</summary>
/// <param name="fallback">The value when the call does not give the argument, for the schema and the help, or
/// null.</param>
internal sealed class NumberParam(string name, bool required, double minimum, double maximum = double.PositiveInfinity,
    double? fallback = null) : ToolParam(name, required)
{
    /// <summary>The value when the call does not give the argument, or null.</summary>
    public double? Default { get; } = fallback;

    public override JsonObject Schema(string tool)
    {
        var schema = new JsonObject { ["type"] = "number" };
        if (double.IsFinite(minimum))
            schema["minimum"] = minimum;
        if (double.IsFinite(maximum))
            schema["maximum"] = maximum;
        if (Default is { } value)
            schema["default"] = value;
        return schema;
    }

    public override string Expected => (double.IsFinite(minimum), double.IsFinite(maximum)) switch
    {
        (true, true) => $"a number from {Text(minimum)} to {Text(maximum)}",
        (true, false) => $"a number from {Text(minimum)}",
        (false, true) => $"a number up to {Text(maximum)}",
        _ => "a number",
    };

    public override bool Fits(JsonNode value) =>
        value.GetValueKind() == JsonValueKind.Number && value.AsValue().TryGetValue(out double number) &&
        double.IsFinite(number) && number >= minimum && number <= maximum;

    private static string Text(double value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>True or false.</summary>
/// <param name="fallback">The value when the call does not give the argument.</param>
internal sealed class FlagParam(string name, bool fallback = false) : ToolParam(name, false)
{
    /// <summary>The value when the call does not give the argument.</summary>
    public bool Default { get; } = fallback;

    public override JsonObject Schema(string tool) => new() { ["type"] = "boolean", ["default"] = Default };

    public override string Expected => "true or false";

    public override bool Fits(JsonNode value) => value.GetValueKind() is JsonValueKind.True or JsonValueKind.False;
}

/// <summary>A list of words from a fixed set, each word once.</summary>
internal sealed class ChoicesParam(string name, IReadOnlyList<string> choices) : ToolParam(name, false)
{
    public IReadOnlyList<string> Choices { get; } = choices;

    public override JsonObject Schema(string tool) => new()
    {
        ["type"] = "array",
        ["items"] = new JsonObject
        {
            ["type"] = "string",
            ["enum"] = new JsonArray(Choices.Select(c => (JsonNode)c).ToArray()),
        },
        ["uniqueItems"] = true,
    };

    public override string Expected => "a list of: " + string.Join(", ", Choices);

    public override bool Fits(JsonNode value)
    {
        if (value is not JsonArray array)
            return false;
        var words = new HashSet<string>(StringComparer.Ordinal);
        return array.All(item => item?.GetValueKind() == JsonValueKind.String &&
                                 Choices.Contains(item.GetValue<string>(), StringComparer.Ordinal) &&
                                 words.Add(item.GetValue<string>()));
    }
}

/// <summary>A list of texts, for example item references. Each text has at most <see cref="TextParam.MaxLength"/>
/// characters.</summary>
/// <param name="minItems">The fewest texts, 1 by default. A list that can be empty, for example the flags that are
/// on, has 0.</param>
internal sealed class TextListParam(string name, bool required, int minItems = 1) : ToolParam(name, required)
{
    public override JsonObject Schema(string tool) => new()
    {
        ["type"] = "array",
        ["items"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = TextParam.MaxLength },
        ["minItems"] = minItems,
    };

    public override string Expected => minItems > 0
        ? $"a list of texts of 1 to {TextParam.MaxLength} characters"
        : $"a list of texts of 1 to {TextParam.MaxLength} characters, or an empty list";

    public override bool Fits(JsonNode value) =>
        value is JsonArray array && array.Count >= minItems && array.All(item =>
            item?.GetValueKind() == JsonValueKind.String && item.GetValue<string>() is { Length: > 0 and <= TextParam.MaxLength });
}

/// <summary>An object of lists of texts by name, for example the triggers of each output of a prefab instance. Each text
/// has at most <see cref="TextParam.MaxLength"/> characters. A list can be empty.</summary>
internal sealed class TextListsParam(string name, bool required) : ToolParam(name, required)
{
    public override JsonObject Schema(string tool) => new()
    {
        ["type"] = "object",
        ["additionalProperties"] = new JsonObject
        {
            ["type"] = "array",
            ["items"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = TextParam.MaxLength },
        },
    };

    public override string Expected => $"an object of lists of texts of 1 to {TextParam.MaxLength} characters";

    public override bool Fits(JsonNode value) =>
        value is JsonObject lists && lists.All(list => list.Value is JsonArray texts && texts.All(item =>
            item?.GetValueKind() == JsonValueKind.String && item.GetValue<string>() is { Length: > 0 and <= TextParam.MaxLength }));
}

/// <summary>A point: three numbers, X, Y and Z in meters. Each number fits a <see cref="float"/>, and the argument can
/// give a bound for each number.</summary>
/// <param name="bound">The largest size of each number, or null for each number that a float holds.</param>
internal sealed class PointParam(string name, bool required, float? bound = null) : ToolParam(name, required)
{
    public override JsonObject Schema(string tool)
    {
        var item = new JsonObject { ["type"] = "number" };
        if (bound is { } most)
        {
            item["minimum"] = -most;
            item["maximum"] = most;
        }
        return new JsonObject
        {
            ["type"] = "array",
            ["items"] = item,
            ["minItems"] = 3,
            ["maxItems"] = 3,
        };
    }

    public override string Expected => bound is { } most
        ? $"three numbers from {(-most).ToString(CultureInfo.InvariantCulture)} to {most.ToString(CultureInfo.InvariantCulture)}"
        : "three numbers";

    public override bool Fits(JsonNode value) =>
        value is JsonArray { Count: 3 } array && array.All(n =>
            n?.GetValueKind() == JsonValueKind.Number && n.AsValue().TryGetValue(out double number) &&
            float.IsFinite((float)number) && Math.Abs(number) <= (bound ?? float.MaxValue));
}

/// <summary>
/// A point form (see <see cref="PointRefs"/>): three numbers, X, Y and Z in meters, or an object with <c>at</c> and an
/// optional <c>offset</c> and <c>axes</c>. The tool resolves the object with <see cref="PointRefs.Resolve"/>.
/// <c>set_fields</c> reads the same forms with <see cref="Form"/>.
/// </summary>
internal sealed class PlaceParam(string name, bool required) : ToolParam(name, required)
{
    private const string AtKey = "at";
    private const string OffsetKey = "offset";
    private const string AxesKey = "axes";

    /// <summary>The words of <c>axes</c>, in the order of <see cref="PointAxes"/>.</summary>
    private static readonly string[] AxesWords = ["system", "local"];

    private static readonly PointParam Numbers = new("point", true);

    public override JsonObject Schema(string tool) => new()
    {
        ["anyOf"] = new JsonArray(Numbers.Schema(tool), new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                [AtKey] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
                [OffsetKey] = Numbers.Schema(tool),
                [AxesKey] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray(AxesWords.Select(w => (JsonNode)w).ToArray()),
                },
            },
            ["required"] = new JsonArray(AtKey),
            ["additionalProperties"] = false,
        }),
    };

    public override string Expected => FormText;

    /// <summary>What a point form must be, for an error.</summary>
    public const string FormText =
        "three numbers, or an object with at and an optional offset of three numbers and axes system or local";

    public override bool Fits(JsonNode value) => Form(value) != null;

    /// <summary>The point form of a JSON value, or null when the value is not a point form.</summary>
    public static PointForm? Form(JsonNode? value)
    {
        if (value is JsonArray && Numbers.Fits(value))
            return PointForm.Fixed(Vector(value));
        if (value is not JsonObject form || form.Any(p => p.Key is not (AtKey or OffsetKey or AxesKey)) ||
            form[AtKey] is not JsonValue at || at.GetValueKind() != JsonValueKind.String ||
            at.GetValue<string>().Trim() is not { Length: > 0 } item)
            return null;
        var offset = form[OffsetKey];
        if (offset != null && !Numbers.Fits(offset))
            return null;
        var axes = form[AxesKey];
        var axesIndex = axes is JsonValue word && word.GetValueKind() == JsonValueKind.String
            ? Array.IndexOf(AxesWords, word.GetValue<string>())
            : -1;
        if (axes != null && axesIndex < 0)
            return null;
        return new PointForm(item, offset != null ? Vector(offset) : Vector3.Zero,
            axes != null ? (PointAxes)axesIndex : PointAxes.System);
    }

    /// <summary>The vector of a list of three numbers that fits <see cref="PointParam"/>.</summary>
    internal static Vector3 Vector(JsonNode value) =>
        new(value[0]!.GetValue<float>(), value[1]!.GetValue<float>(), value[2]!.GetValue<float>());
}

/// <summary>
/// A rotation form (see <see cref="RotationForm"/>): three angles in degrees, as the Inspector shows a rotation, or an
/// object with <c>look_at</c>, a point form, and an optional <c>up</c> of three numbers. <c>set_fields</c> reads the
/// same forms with <see cref="Form"/>.
/// </summary>
internal sealed class RotationParam(string name, bool required) : ToolParam(name, required)
{
    private const string LookAtKey = "look_at";
    private const string UpKey = "up";

    private static readonly PointParam Numbers = new("angles", true);

    private static readonly PlaceParam Point = new("look_at", true);

    public override JsonObject Schema(string tool) => new()
    {
        ["anyOf"] = new JsonArray(Numbers.Schema(tool), new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { [LookAtKey] = Point.Schema(tool), [UpKey] = Numbers.Schema(tool) },
            ["required"] = new JsonArray(LookAtKey),
            ["additionalProperties"] = false,
        }),
    };

    public override string Expected => FormText;

    /// <summary>What a rotation form must be, for an error.</summary>
    public const string FormText = "three angles in degrees, or " + LookAtText;

    /// <summary>What a look-at form must be, for an error.</summary>
    public const string LookAtText = "an object with look_at, a point form, and an optional up of three numbers";

    public override bool Fits(JsonNode value) => Form(value) != null;

    /// <summary>The rotation form of a JSON value, or null when the value is not a rotation form.</summary>
    public static RotationForm? Form(JsonNode? value)
    {
        if (value is JsonArray && Numbers.Fits(value))
            return new RotationForm { Degrees = PlaceParam.Vector(value) };
        if (value is not JsonObject form || form.Any(p => p.Key is not (LookAtKey or UpKey)) ||
            PlaceParam.Form(form[LookAtKey]) is not { } point)
            return null;
        var up = form[UpKey];
        if (up != null && !Numbers.Fits(up))
            return null;
        return new RotationForm { LookAt = point, Up = up != null ? PlaceParam.Vector(up) : Vector3.UnitY };
    }
}

/// <summary>A list of points, for example the points of a route: each point is three numbers, X, Y and Z in meters, that
/// fit a <see cref="float"/>. The list has at least <paramref name="minItems"/> points. The tool checks the most points,
/// because a setting gives the limit.</summary>
/// <param name="bound">The largest size of each number, or null for each number that fits a <see cref="float"/>.</param>
internal sealed class PointsParam(string name, bool required, int minItems, float? bound = null) : ToolParam(name, required)
{
    private readonly PointParam point = new("point", true, bound);

    public override JsonObject Schema(string tool) => new()
    {
        ["type"] = "array",
        ["items"] = point.Schema(tool),
        ["minItems"] = minItems,
    };

    public override string Expected => $"a list of {minItems} or more points, each {point.Expected}";

    public override bool Fits(JsonNode value) =>
        value is JsonArray array && array.Count >= minItems && array.All(p => p != null && point.Fits(p));
}

/// <summary>A list of numbers, for example the size of a zone or a color. The list has a fixed range of counts, and each
/// number fits a <see cref="float"/>. A list of whole numbers, for example a place on the nav map, takes only whole
/// numbers that fit an <see cref="int"/>. The argument can give a range for each number, for example 0 to 255 for the
/// red, the green and the blue of a color.</summary>
/// <param name="whole">True for a list of whole numbers.</param>
/// <param name="minimum">The smallest value of each number.</param>
/// <param name="maximum">The largest value of each number.</param>
internal sealed class NumbersParam(string name, bool required, int minItems, int maxItems, bool whole = false,
    double minimum = double.NegativeInfinity, double maximum = double.PositiveInfinity)
    : ToolParam(name, required)
{
    public override JsonObject Schema(string tool)
    {
        var item = new JsonObject { ["type"] = whole ? "integer" : "number" };
        if (double.IsFinite(minimum))
            item["minimum"] = minimum;
        if (double.IsFinite(maximum))
            item["maximum"] = maximum;
        return new JsonObject
        {
            ["type"] = "array",
            ["items"] = item,
            ["minItems"] = minItems,
            ["maxItems"] = maxItems,
        };
    }

    public override string Expected
    {
        get
        {
            var count = minItems == maxItems ? $"{minItems}" : $"{minItems} to {maxItems}";
            var list = whole ? $"a list of {count} whole numbers" : $"a list of {count} numbers";
            return (double.IsFinite(minimum), double.IsFinite(maximum)) switch
            {
                (true, true) => $"{list}, each from {Text(minimum)} to {Text(maximum)}",
                (true, false) => $"{list}, each from {Text(minimum)}",
                (false, true) => $"{list}, each up to {Text(maximum)}",
                _ => list,
            };
        }
    }

    public override bool Fits(JsonNode value) =>
        value is JsonArray array && array.Count >= minItems && array.Count <= maxItems && array.All(n =>
            n?.GetValueKind() == JsonValueKind.Number && (whole
                ? n.AsValue().TryGetValue(out int item) && item >= minimum && item <= maximum
                : n.AsValue().TryGetValue(out double number) && float.IsFinite((float)number) && number >= minimum &&
                  number <= maximum));

    private static string Text(double value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// A list of rows, each an object with arguments of its own, for example the moves of <c>scene_transform</c>. The
/// check reads each row as the arguments of a tool, so an error names the row and the argument, for example
/// <c>moves[2].position</c>. The list has at least <paramref name="minItems"/> rows, one by default. An empty list can
/// remove all rows, for example the encounters of a zone. Usually the tool checks the most rows, because a setting gives
/// the limit. A fixed limit of the data, for example the rows of one prefab field, is <paramref name="maxItems"/>.
/// </summary>
/// <remarks>The help of a member is the help of <c>&lt;list&gt;.&lt;member&gt;</c> of the tool when
/// <c>agent-tools.json</c> has it, else the help of the member name. So a member can have the name of its list, for
/// example <c>equipment[0].equipment</c>.</remarks>
/// <param name="maxItems">The most rows, or null when the tool checks the most rows.</param>
internal sealed class RowsParam(string name, bool required, IReadOnlyList<ToolParam> members, int minItems = 1,
    int? maxItems = null) : ToolParam(name, required)
{
    public IReadOnlyList<ToolParam> Members { get; } = members;

    public override JsonObject Schema(string tool)
    {
        var schema = new JsonObject
        {
            ["type"] = "array",
            ["items"] = ToolInput.ObjectSchema(tool, Members, Name),
            ["minItems"] = minItems,
        };
        if (maxItems is { } most)
            schema["maxItems"] = most;
        return schema;
    }

    public override string Expected =>
        (maxItems is { } most ? $"a list of at most {most} objects with: " : "a list of objects with: ") +
        string.Join(", ", Members.Select(m => m.Name));

    public override bool Fits(JsonNode value) =>
        value is JsonArray array && array.Count >= minItems && array.Count <= (maxItems ?? int.MaxValue) &&
        array.All(r => r is JsonObject);
}

/// <summary>
/// A list of objects with a <c>kind</c>, for example the inputs of <c>mission_dry_run</c>. The schema gives the kinds and
/// the fields of the items. The handler reads each item and gives the reason for an item that does not fit, because the
/// fields of an item depend on its kind.
/// </summary>
/// <param name="kinds">The words of <c>kind</c>.</param>
/// <param name="fields">The schema of each field of an item, without <c>kind</c>.</param>
internal sealed class ObjectsParam(string name, bool required, IReadOnlyCollection<string> kinds,
    IReadOnlyDictionary<string, JsonObject> fields) : ToolParam(name, required)
{
    public override JsonObject Schema(string tool)
    {
        var properties = new JsonObject
        {
            ["kind"] = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray(kinds.Select(k => (JsonNode)k).ToArray()),
            },
        };
        foreach (var (field, schema) in fields)
            properties[field] = schema.DeepClone();
        return new JsonObject
        {
            ["type"] = "array",
            ["items"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = new JsonArray("kind"),
                ["additionalProperties"] = false,
            },
        };
    }

    public override string Expected => "a list of objects, each with a kind";

    public override bool Fits(JsonNode value) => value is JsonArray array && array.All(item => item is JsonObject);
}

/// <summary>An object of field values by INI key, with at least one field, for example the fields of
/// <c>set_fields</c>. The command of the tool checks each value, so the schema takes each JSON value.</summary>
internal sealed class FieldsParam(string name, bool required) : ToolParam(name, required)
{
    public override JsonObject Schema(string tool) => new() { ["type"] = "object", ["minProperties"] = 1 };

    public override string Expected => "an object with at least one field";

    public override bool Fits(JsonNode value) => value is JsonObject { Count: > 0 };
}

/// <summary>
/// The steps of <c>edit_batch</c>: a list of objects with the name of a tool and its arguments, with at least one step.
/// The schema names the edit tools. The check takes each tool name, so the handler gives the reason for a tool that
/// cannot be a step.
/// </summary>
/// <param name="tools">The names of the tools that can be steps. The schema reads them at its first use, after the tool
/// table exists.</param>
internal sealed class StepsParam(string name, Func<IEnumerable<string>> tools) : ToolParam(name, true)
{
    public override JsonObject Schema(string tool) => new()
    {
        ["type"] = "array",
        ["minItems"] = 1,
        ["items"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["tool"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray(tools().Select(t => (JsonNode)t).ToArray()),
                    ["description"] = AgentTexts.Field(tool, "tool"),
                },
                ["arguments"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = AgentTexts.Field(tool, "arguments"),
                },
            },
            ["required"] = new JsonArray("tool"),
            ["additionalProperties"] = false,
        },
    };

    public override string Expected => "a list of steps, each an object with a tool and its arguments";

    public override bool Fits(JsonNode value) =>
        value is JsonArray { Count: > 0 } array && array.All(item =>
            item is JsonObject step && step["tool"]?.GetValueKind() == JsonValueKind.String &&
            step.All(p => p.Key == "tool" || p.Key == "arguments" && p.Value is null or JsonObject));
}

/// <summary>
/// An argument with the JSON Schema of another layer, as that layer gives it, for example the commands of
/// <c>mission_edit</c> with the schema of <c>MissionJson.Schema()</c>. The check reads only the JSON type, because the
/// reader of that layer checks the value and gives the reason for a value that does not fit.
/// </summary>
/// <param name="schema">Gives the schema of the value, without the help text. The tool table reads it at the first use
/// of the input schema, so a large schema does not load with the table.</param>
internal sealed class SchemaParam(string name, bool required, JsonValueKind type, Func<JsonObject> schema)
    : ToolParam(name, required)
{
    public override JsonObject Schema(string tool) => (JsonObject)schema().DeepClone();

    public override string Expected => type switch
    {
        JsonValueKind.Array => "a list",
        JsonValueKind.Object => "an object",
        _ => "a value of the schema",
    };

    public override bool Fits(JsonNode value) => value.GetValueKind() == type;
}

/// <summary>An object with arguments of its own. The help of a member is the help of <c>&lt;object&gt;.&lt;member&gt;</c>
/// of the tool when <c>agent-tools.json</c> has it, else the help of the member name, as for the members of a
/// <see cref="RowsParam"/>.</summary>
/// <param name="required">True when the call must give the object.</param>
internal sealed class GroupParam(string name, IReadOnlyList<ToolParam> members, bool required = false)
    : ToolParam(name, required)
{
    public IReadOnlyList<ToolParam> Members { get; } = members;

    public override JsonObject Schema(string tool) => ToolInput.ObjectSchema(tool, Members, Name);

    public override string Expected => "an object with: " + string.Join(", ", Members.Select(m => m.Name));

    public override bool Fits(JsonNode value) => value is JsonObject;
}

/// <summary>
/// The arguments of a tool: the schema that <c>tools/list</c> gives, and the check of the arguments of a call. The
/// check gives <c>invalid_argument</c> with the detail <see cref="BadArgument"/> and the reason.
/// </summary>
internal sealed class ToolInput(params ToolParam[] parameters)
{
    /// <summary>The detail code of an argument that does not fit the schema.</summary>
    public const string BadArgument = "BadArgument";

    public IReadOnlyList<ToolParam> Parameters { get; } = parameters;

    /// <summary>A tool without arguments.</summary>
    public static readonly ToolInput None = new();

    /// <summary>The most characters of the name of an unknown argument in an error.</summary>
    private const int MaxShownName = 64;

    /// <summary>
    /// The definitions that the schemas of the arguments name with <c>$ref</c>, or null. A <c>$ref</c> of the form
    /// <c>#/$defs/&lt;name&gt;</c> resolves only at the root of the schema, so the input schema gives them at its root.
    /// The tool table reads them at the first use of the input schema.
    /// </summary>
    public Func<JsonObject>? Definitions { get; init; }

    /// <summary>The schema of the arguments, with the help of each argument, and the definitions at the root.</summary>
    public JsonObject Schema(string tool)
    {
        var schema = ObjectSchema(tool, Parameters);
        if (Definitions != null)
            schema["$defs"] = Definitions().DeepClone();
        return schema;
    }

    /// <param name="list">The name of the list of a row or of an object argument, for the help of its members, or
    /// null.</param>
    internal static JsonObject ObjectSchema(string tool, IReadOnlyList<ToolParam> parameters, string? list = null)
    {
        var properties = new JsonObject();
        foreach (var parameter in parameters)
        {
            var schema = parameter.Schema(tool);
            schema["description"] = list != null && AgentTexts.Tool(tool).Fields.TryGetValue($"{list}.{parameter.Name}",
                out var own)
                ? own
                : AgentTexts.Field(tool, parameter.Name);
            properties[parameter.Name] = schema;
        }
        var result = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["additionalProperties"] = false,
        };
        if (parameters.Any(p => p.Required))
            result["required"] = new JsonArray(parameters.Where(p => p.Required).Select(p => (JsonNode)p.Name).ToArray());
        return result;
    }

    /// <summary>Checks the arguments of a call. A null value counts as a missing argument.</summary>
    /// <exception cref="EditException"><see cref="EditErrorKind.InvalidArgument"/> with the detail
    /// <see cref="BadArgument"/>.</exception>
    public ToolArgs Read(string tool, JsonObject? arguments) => Read(tool, Parameters, arguments, null);

    private static ToolArgs Read(string tool, IReadOnlyList<ToolParam> parameters, JsonObject? arguments, string? parent)
    {
        string Path(string name) => parent == null ? name : $"{parent}.{name}";
        var values = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        var groups = new Dictionary<string, ToolArgs>(StringComparer.Ordinal);
        var rows = new Dictionary<string, IReadOnlyList<ToolArgs>>(StringComparer.Ordinal);
        foreach (var (name, value) in arguments ?? [])
        {
            var parameter = parameters.FirstOrDefault(p => p.Name == name);
            if (parameter == null)
            {
                // The name of an unknown argument can be long, so the error gives its start only.
                var shown = Path(name.Length > MaxShownName ? name[..MaxShownName] + "..." : name);
                throw Bad(shown, parameters.Count == 0
                    ? AgentTexts.Error("argument_none", ("tool", tool), ("name", shown))
                    : AgentTexts.Error("argument_unknown", ("tool", tool), ("name", shown),
                        ("names", string.Join(", ", parameters.Select(p => p.Name)))));
            }
            if (value == null)
                continue;
            if (!parameter.Fits(value))
                throw Bad(Path(name), AgentTexts.Error("argument_type", ("name", Path(name)), ("expected", parameter.Expected)));
            values[name] = value;
            if (parameter is GroupParam group)
                groups[name] = Read(tool, group.Members, (JsonObject)value, Path(name));
            if (parameter is RowsParam list)
            {
                rows[name] = value.AsArray()
                    .Select((row, i) => Read(tool, list.Members, (JsonObject)row!, Path($"{name}[{i}]")))
                    .ToList();
            }
        }
        foreach (var parameter in parameters.Where(p => p.Required && !values.ContainsKey(p.Name)))
            throw Bad(Path(parameter.Name), AgentTexts.Error("argument_missing", ("name", Path(parameter.Name))));
        return new ToolArgs(parameters, values, groups, rows);
    }

    /// <summary>The error of an argument that does not fit: <c>invalid_argument</c> with the detail
    /// <see cref="BadArgument"/> and the name of the argument.</summary>
    internal static EditException Bad(string field, string message) =>
        new(new EditError(EditErrorKind.InvalidArgument, BadArgument, message) { Field = field });
}

/// <summary>The checked arguments of a call. Each accessor gives the default of a missing argument.</summary>
internal sealed class ToolArgs(IReadOnlyList<ToolParam> parameters, IReadOnlyDictionary<string, JsonNode> values,
    IReadOnlyDictionary<string, ToolArgs> groups, IReadOnlyDictionary<string, IReadOnlyList<ToolArgs>> rows)
{
    /// <summary>True when the call gives the argument.</summary>
    public bool Has(string name) => values.ContainsKey(name);

    /// <summary>A text, the default of its argument, or null.</summary>
    public string? Text(string name) =>
        values.TryGetValue(name, out var value) ? value.GetValue<string>()
        : parameters.OfType<TextParam>().FirstOrDefault(p => p.Name == name)?.Default;

    /// <summary>A whole number, the default of its argument, or null.</summary>
    public long? Whole(string name) =>
        values.TryGetValue(name, out var value) ? value.GetValue<long>()
        : parameters.OfType<WholeParam>().FirstOrDefault(p => p.Name == name)?.Default;

    /// <summary>A number, the default of its argument, or null.</summary>
    public double? Number(string name) =>
        values.TryGetValue(name, out var value) ? value.GetValue<double>()
        : parameters.OfType<NumberParam>().FirstOrDefault(p => p.Name == name)?.Default;

    /// <summary>True or false. A missing argument gives the default of its argument.</summary>
    public bool Flag(string name) =>
        values.TryGetValue(name, out var value) ? value.GetValue<bool>()
        : parameters.OfType<FlagParam>().FirstOrDefault(p => p.Name == name)?.Default ?? false;

    /// <summary>The texts of a list, or null when the call does not give the list. Examples are the words of a
    /// <see cref="ChoicesParam"/> and the references of a <see cref="TextListParam"/>.</summary>
    public IReadOnlyList<string>? Texts(string name) =>
        values.TryGetValue(name, out var value) ? value.AsArray().Select(v => v!.GetValue<string>()).ToList() : null;

    /// <summary>A point, or null.</summary>
    public Vector3? Point(string name) => values.TryGetValue(name, out var value)
        ? new Vector3(value[0]!.GetValue<float>(), value[1]!.GetValue<float>(), value[2]!.GetValue<float>())
        : null;

    /// <summary>The point form of a <see cref="PlaceParam"/>, or null.</summary>
    public PointForm? Place(string name) => values.TryGetValue(name, out var value) ? PlaceParam.Form(value) : null;

    /// <summary>The rotation form of a <see cref="RotationParam"/>, or null.</summary>
    public RotationForm? Rotation(string name) => values.TryGetValue(name, out var value) ? RotationParam.Form(value) : null;

    /// <summary>The JSON value of an argument, or null when the call does not give it.</summary>
    public JsonNode? Node(string name) => values.GetValueOrDefault(name);

    /// <summary>The arguments of an object argument, or null.</summary>
    public ToolArgs? Group(string name) => groups.GetValueOrDefault(name);

    /// <summary>The arguments of each row of a <see cref="RowsParam"/>, in order, or null when the call does not give
    /// the list.</summary>
    public IReadOnlyList<ToolArgs>? Rows(string name) => rows.GetValueOrDefault(name);

    /// <summary>The points of a <see cref="PointsParam"/>, or null when the call does not give the list.</summary>
    public IReadOnlyList<Vector3>? Points(string name) => values.TryGetValue(name, out var value)
        ? value.AsArray().Select(p => new Vector3(p![0]!.GetValue<float>(), p[1]!.GetValue<float>(), p[2]!.GetValue<float>()))
            .ToList()
        : null;

    /// <summary>The numbers of a <see cref="NumbersParam"/>, or null when the call does not give the list.</summary>
    public IReadOnlyList<float>? Numbers(string name) =>
        values.TryGetValue(name, out var value) ? value.AsArray().Select(n => n!.GetValue<float>()).ToList() : null;

    /// <summary>The whole numbers of a <see cref="NumbersParam"/> of whole numbers, or null when the call does not give
    /// the list.</summary>
    public IReadOnlyList<int>? Wholes(string name) =>
        values.TryGetValue(name, out var value) ? value.AsArray().Select(n => n!.GetValue<int>()).ToList() : null;
}
